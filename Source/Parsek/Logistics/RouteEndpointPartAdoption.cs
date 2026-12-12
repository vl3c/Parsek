using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using static Parsek.Logistics.RouteEndpointPartScope;

namespace Parsek.Logistics
{
    /// <summary>
    /// One endpoint's adopted part set: the part flightIDs a route treats as that endpoint's own
    /// from the moment the player re-captured them, plus the endpoint binding they were captured
    /// against. Persisted in <see cref="Route.AdoptedEndpointParts"/>.
    /// </summary>
    internal sealed class RouteEndpointAdoptedParts
    {
        /// <summary>The endpoint's <see cref="RouteEndpoint.RootPartUId"/> at adoption (0 = none).</summary>
        public uint EndpointRootPartUId;

        /// <summary>The endpoint's <see cref="RouteEndpoint.VesselPersistentId"/> at adoption.</summary>
        public uint EndpointVesselPersistentId;

        /// <summary>The endpoint's normalized launch guid at adoption; null = unknown.</summary>
        public string EndpointLaunchGuid;

        /// <summary>UT of the adoption; -1 when unknown. Informational (log / audit) only.</summary>
        public double AdoptedUT = -1.0;

        /// <summary>
        /// The endpoint's parts at adoption, by <c>Part.flightID</c>. A flightID is assigned per
        /// launch and survives docking, undocking and save / load, where a part
        /// <c>persistentId</c> is baked into the .craft and reused by a later launch of the same
        /// craft once the original is gone.
        /// </summary>
        public HashSet<uint> PartFlightIds = new HashSet<uint>();
    }

    /// <summary>
    /// Re-captures a route's endpoint part sets from what is docked right now (owner ruling
    /// 2026-10-07, the Logistics window's Update parts). <see cref="RouteEndpointPartScope"/>
    /// restricts deliveries, capacity reads and debits to the parts a route RECORDED as the
    /// endpoint's, and stock records no dock time, so a module the player permanently docks to a
    /// station after recording its route reads exactly like a visitor and gets no cargo. Adopting
    /// the endpoint's current parts lets the player opt such a module in: the scope consults the
    /// adopted set BEFORE the recorded sets and admits every docked piece holding an adopted part,
    /// while a craft docked after the adoption still falls outside it.
    ///
    /// <para>WHAT A PRESS MAY TAKE (<see cref="DecideCapture"/>): a size rule the player can
    /// predict. The endpoint's own pieces (as the scope resolves them today: its root plus its
    /// adopted, else recorded, parts) are always kept, and their part count is the endpoint's
    /// own size. Everything else docked to it falls into foreign clusters, one per docking
    /// point (all that is reachable through it), and a cluster is taken only when it has
    /// strictly FEWER parts than the endpoint's own pieces. So a station takes the smaller
    /// modules docked to it, while a lander parked at a station (or a depot module docked into
    /// one) leaves the larger station out and keeps its own parts, whichever craft KSP made the
    /// vessel's root. Inside a taken cluster, the pieces that are another of the route's
    /// endpoints and the pieces holding the root part the route's recordings name for its
    /// transport stay out; any other smaller docked ship is taken, which is why the hover says
    /// to undock visitors first. A module with as many parts as the station, or more, is left
    /// out too: stock records nothing that tells it from a host.</para>
    ///
    /// <para>BINDING. An adoption belongs to the endpoint binding it was captured against, matched
    /// the way the recorded sets are matched to an endpoint: by the endpoint's root part flightID
    /// when it has one, else by its vessel persistentId gated by the launch guid
    /// (<see cref="BindingMatches"/>). Only <see cref="RouteEndpointTransfer"/> rewrites those
    /// fields on a committed route, so a transfer to another vessel leaves the adoption behind
    /// (the scope simply does not find it; the next adoption prunes it), while a part that
    /// undocks is simply not aboard and is not found either.</para>
    ///
    /// <para>LIFECYCLE. The adoption lives on the <see cref="Route"/> instance like the player's
    /// other route settings (name, priority, cadence): the ROUTE codec persists it, a cold load
    /// reads the save's copy, and an in-session rewind or load reconcile keeps the live instance
    /// and with it the adoption. It names physical parts by launch-unique id, so in a world
    /// rewound to before the module docked the module's parts are just not aboard, and docking
    /// the same module again re-admits it.</para>
    /// </summary>
    internal static class RouteEndpointPartAdoption
    {
        private const string Tag = RouteOrchestrator.Tag;
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        /// <summary>A composite where neither the endpoint's root nor any part set is known.</summary>
        internal const string RefusedOwnPartsUnknown = "own-parts-unknown";
        /// <summary>A composite holding neither the endpoint's root nor any of its parts.</summary>
        internal const string RefusedEndpointNotAboard = "endpoint-not-aboard";
        /// <summary>No part with a readable flightID.</summary>
        internal const string RefusedNoReadableParts = "no-readable-parts";

        /// <summary>One resolved endpoint vessel reduced to what the decision reads.</summary>
        internal sealed class CapturedVessel
        {
            public string Name;
            public List<PartRecord> Parts;
            public List<DockNodeRecord> Nodes;
            /// <summary>What each part stores, same indices as <see cref="Parts"/>; null when
            /// not read (the press then counts parts only).</summary>
            public List<PartStorageCapacity> Capacities;
        }

        /// <summary>
        /// Resolves one endpoint and reads its current parts and dock nodes. Returns false with a
        /// reason when the endpoint does not resolve to a live vessel. May rebind the route's
        /// endpoint as a side effect (the live resolver runs <see cref="RouteEndpointTransfer"/>).
        /// </summary>
        internal delegate bool EndpointPartCapture(
            RouteEndpoint endpoint, out CapturedVessel vessel, out string reason);

        /// <summary>What the action did for one endpoint.</summary>
        internal struct EndpointAdoptionResult
        {
            public bool IsOrigin;
            public int StopIndex;
            public bool Adopted;
            /// <summary>Resolved, but the decision refused it (<see cref="Reason"/> says why).</summary>
            public bool Refused;
            public string VesselName;
            /// <summary>Parts adopted (0 when not adopted).</summary>
            public int PartCount;
            /// <summary>Docked pieces left out of a taken cluster (another endpoint, the transport).</summary>
            public int ExcludedPieces;
            /// <summary>The endpoint's own size on a docked composite; -1 when not docked.</summary>
            public int OwnPartCount;
            /// <summary>Part counts of the foreign clusters left out for not being smaller than
            /// the endpoint's own pieces; null or empty when none.</summary>
            public List<int> LeftOutClusterSizes;
            /// <summary>Parts in the endpoint's adoption before this call; -1 when it had none.</summary>
            public int PreviousPartCount;
            /// <summary>Parts the endpoint's scope admits after the call and did not before.</summary>
            public int PartsAdded;
            /// <summary>Parts the endpoint's scope admitted before the call and no longer does.</summary>
            public int PartsRemoved;
            /// <summary>This endpoint's share of <see cref="AdoptionResult.Change"/> (normalized);
            /// null when the endpoint was not adopted.</summary>
            public DepotConfigurationChange Change;
            /// <summary>Why the endpoint was not adopted; null when it was.</summary>
            public string Reason;
        }

        /// <summary>What one <see cref="AdoptCurrentParts(Route, double, EndpointPartCapture, Func{RouteEndpoint, HashSet{uint}}, ICollection{uint})"/> call did.</summary>
        internal sealed class AdoptionResult
        {
            public readonly List<EndpointAdoptionResult> Endpoints = new List<EndpointAdoptionResult>();
            public int AdoptedCount;
            public int RefusedCount;
            public int UnresolvedCount;
            public int PrunedCount;
            /// <summary>True for a <see cref="PreviewCurrentParts(Route)"/> dry run: nothing was
            /// stored.</summary>
            public bool IsPreview;
            /// <summary>The route's stored adoptions after the run differ from those before it
            /// (an entry added, replaced with another part set, or pruned; a different
            /// <see cref="RouteEndpointAdoptedParts.AdoptedUT"/> alone does not count). For a
            /// preview: what the press WOULD store differs. It can be true while
            /// <see cref="Change"/> is unchanged: an endpoint with no recorded set already used
            /// the whole vessel, so adopting it moves no part, yet a ship docked later then
            /// stays out.</summary>
            public bool AdoptionsChanged;
            /// <summary>The change in the parts the endpoints use, summed over every adopted
            /// endpoint (<see cref="RouteDepotConfigurationChange"/>), normalized.</summary>
            public readonly DepotConfigurationChange Change = new DepotConfigurationChange();
        }

        /// <summary>
        /// True when <paramref name="entry"/> was captured against <paramref name="endpoint"/>'s
        /// current binding. With a root part flightID on the endpoint, the roots must be equal
        /// (launch-unique). Without one, the entry must carry no root either, the vessel
        /// persistentIds must be equal and nonzero, and the launch guids must not conclusively
        /// differ: a persistentId is craft-baked, so a bare pid match can name a different launch.
        /// </summary>
        internal static bool BindingMatches(RouteEndpointAdoptedParts entry, RouteEndpoint endpoint)
        {
            if (entry == null) return false;
            if (endpoint.RootPartUId != 0u)
                return entry.EndpointRootPartUId == endpoint.RootPartUId;
            if (entry.EndpointRootPartUId != 0u) return false;
            if (endpoint.VesselPersistentId == 0u
                || entry.EndpointVesselPersistentId != endpoint.VesselPersistentId)
            {
                return false;
            }
            return !VesselLaunchIdentity.GuidsConclusivelyDiffer(entry.EndpointLaunchGuid, endpoint.LaunchGuid);
        }

        /// <summary>
        /// The adopted part flightIDs for <paramref name="endpoint"/> of <paramref name="route"/>,
        /// or null when the route holds no adoption for that binding (or an empty one). Returns the
        /// stored set itself; callers only read it.
        /// </summary>
        internal static HashSet<uint> FindAdoptedPartFlightIds(Route route, RouteEndpoint endpoint)
        {
            return FindAdopted(route?.AdoptedEndpointParts, endpoint);
        }

        private static HashSet<uint> FindAdopted(List<RouteEndpointAdoptedParts> entries, RouteEndpoint endpoint)
        {
            if (entries == null) return null;
            for (int i = 0; i < entries.Count; i++)
            {
                RouteEndpointAdoptedParts entry = entries[i];
                if (entry?.PartFlightIds == null || entry.PartFlightIds.Count == 0) continue;
                if (BindingMatches(entry, endpoint)) return entry.PartFlightIds;
            }
            return null;
        }

        /// <summary>The latest <see cref="RouteEndpointAdoptedParts.AdoptedUT"/> on the route,
        /// or -1 when it has no dated adoption (the Logistics hover's "Last updated" clause).</summary>
        internal static double LastAdoptedUT(Route route)
        {
            double latest = -1.0;
            List<RouteEndpointAdoptedParts> entries = route?.AdoptedEndpointParts;
            if (entries == null) return latest;
            for (int i = 0; i < entries.Count; i++)
            {
                RouteEndpointAdoptedParts entry = entries[i];
                if (entry != null && entry.AdoptedUT > latest) latest = entry.AdoptedUT;
            }
            return latest;
        }

        /// <summary>What <see cref="DecideCapture"/> decided for one endpoint.</summary>
        internal sealed class CaptureDecision
        {
            /// <summary>The part flightIDs to adopt; null when refused (<see cref="Refusal"/>).</summary>
            public HashSet<uint> AdoptFlightIds;

            /// <summary>The endpoint's own size: the part count of its own pieces on a docked
            /// composite; -1 when the vessel is not docked (or the decision refused).</summary>
            public int OwnPartCount = -1;

            /// <summary>Docked pieces left out of an adopted cluster (another endpoint's own
            /// pieces, pieces holding the route's transport root).</summary>
            public int ExcludedPieces;

            /// <summary>The part count of every foreign cluster left out for not being smaller
            /// than the endpoint's own pieces, in part order.</summary>
            public List<int> LeftOutClusterSizes = new List<int>();

            /// <summary>Why nothing may be adopted; null when <see cref="AdoptFlightIds"/> is set.</summary>
            public string Refusal;
        }

        /// <summary>
        /// THE DECISION, pure: which parts of the vessel resolved for an endpoint a press may
        /// adopt as that endpoint's own.
        /// <list type="bullet">
        /// <item>No settled dock seam: the vessel is one craft, every readable part.</item>
        /// <item>Docked: the endpoint's own pieces (<paramref name="self"/>, as the scope
        /// resolves them: the piece with its root plus the pieces with its adopted, else
        /// recorded, parts) must be found (<see cref="RefusedOwnPartsUnknown"/> /
        /// <see cref="RefusedEndpointNotAboard"/>). Their part count is the endpoint's own
        /// size. With the own pieces removed from the composite's part tree, and the dock
        /// seams between the remaining pieces kept, what is left falls into FOREIGN CLUSTERS:
        /// everything reachable through one docking point (a lander at a station sees the
        /// whole station, modules included, as one cluster; a station with three new modules
        /// sees three). A cluster is taken only when it has strictly fewer parts than the
        /// own size; an equal or larger one is a host the endpoint docked into, or a bigger
        /// visitor, and is left out (<see cref="CaptureDecision.LeftOutClusterSizes"/>). Part
        /// count, not mass: fuel changes mass, and stock's dominant-vessel pick (vessel type
        /// first) says nothing about which craft is the station.</item>
        /// <item>Inside a taken cluster, a piece another endpoint owns
        /// (<paramref name="otherEndpoints"/>) or holding a part named in
        /// <paramref name="transportRootFlightIds"/> stays out
        /// (<see cref="CaptureDecision.ExcludedPieces"/>). The endpoint's own pieces are
        /// always adopted, so an endpoint whose every cluster is left out re-adopts its own
        /// pieces: that is not a refusal. With a recorded or adopted set that is what its scope
        /// already keeps; with neither, the scope fell back to the whole vessel, so the press
        /// narrows it to the root piece plus the smaller clusters.</item>
        /// </list>
        /// </summary>
        internal static CaptureDecision DecideCapture(
            IReadOnlyList<PartRecord> parts,
            IReadOnlyList<DockNodeRecord> nodes,
            OwnPartSets self,
            IReadOnlyList<OwnPartSets> otherEndpoints,
            ICollection<uint> transportRootFlightIds)
        {
            var decision = new CaptureDecision();

            var readable = new HashSet<uint>();
            if (parts != null)
                for (int i = 0; i < parts.Count; i++)
                    if (parts[i].FlightId != 0u) readable.Add(parts[i].FlightId);
            if (readable.Count == 0)
            {
                decision.Refusal = RefusedNoReadableParts;
                return decision;
            }

            List<SeamEdge> seams = CollectSettledSeamEdges(parts, nodes);
            if (seams.Count == 0)
            {
                decision.AdoptFlightIds = readable;
                return decision;
            }

            int[] piece = LabelComponents(parts, seams);
            HashSet<int> own = OwnComponents(parts, piece, self);
            if (own.Count == 0)
            {
                bool anythingKnown = self.RootPartUId != 0u
                    || (self.AdoptedPartFlightIds != null && self.AdoptedPartFlightIds.Count > 0)
                    || (self.RecordedPartPids != null && self.RecordedPartPids.Count > 0);
                decision.Refusal = anythingKnown ? RefusedEndpointNotAboard : RefusedOwnPartsUnknown;
                return decision;
            }

            var isOwn = new bool[parts.Count];
            int ownPartCount = 0;
            for (int i = 0; i < parts.Count; i++)
            {
                if (!own.Contains(piece[i])) continue;
                isOwn[i] = true;
                ownPartCount++;
            }
            decision.OwnPartCount = ownPartCount;

            // Foreign clusters: the part tree with only the edges between an own part and a
            // foreign part cut. Every such edge is a settled seam (an own piece is a seam-cut
            // component), and every seam between two foreign pieces stays joined.
            var boundary = new List<SeamEdge>();
            for (int e = 0; e < seams.Count; e++)
            {
                if (isOwn[seams[e].ChildIndex] != isOwn[seams[e].ParentIndex])
                    boundary.Add(seams[e]);
            }
            int[] cluster = LabelComponents(parts, boundary);

            // Size every foreign cluster, in part order.
            var clusterOrder = new List<int>();
            var clusterSize = new Dictionary<int, int>();
            for (int i = 0; i < parts.Count; i++)
            {
                if (isOwn[i]) continue;
                if (!clusterSize.TryGetValue(cluster[i], out int size))
                {
                    clusterOrder.Add(cluster[i]);
                    size = 0;
                }
                clusterSize[cluster[i]] = size + 1;
            }
            var taken = new HashSet<int>();
            for (int c = 0; c < clusterOrder.Count; c++)
            {
                int size = clusterSize[clusterOrder[c]];
                if (size < ownPartCount) taken.Add(clusterOrder[c]);
                else decision.LeftOutClusterSizes.Add(size);
            }

            // Inside a taken cluster, the pieces another endpoint of the route owns and the
            // pieces holding the transport's root stay out. Own pieces are in no cluster, so
            // they are never left out, whatever those lists name.
            var excluded = new HashSet<int>();
            if (otherEndpoints != null)
            {
                for (int o = 0; o < otherEndpoints.Count; o++)
                {
                    foreach (int p in OwnComponents(parts, piece, otherEndpoints[o]))
                        if (!own.Contains(p)) excluded.Add(p);
                }
            }
            if (transportRootFlightIds != null && transportRootFlightIds.Count > 0)
            {
                for (int i = 0; i < parts.Count; i++)
                {
                    uint flightId = parts[i].FlightId;
                    if (flightId == 0u || !transportRootFlightIds.Contains(flightId)) continue;
                    if (!isOwn[i]) excluded.Add(piece[i]);
                }
            }

            var adopt = new HashSet<uint>();
            var excludedInTaken = new HashSet<int>();
            for (int i = 0; i < parts.Count; i++)
            {
                if (!isOwn[i])
                {
                    if (!taken.Contains(cluster[i])) continue;
                    if (excluded.Contains(piece[i]))
                    {
                        excludedInTaken.Add(piece[i]);
                        continue;
                    }
                }
                if (parts[i].FlightId != 0u) adopt.Add(parts[i].FlightId);
            }
            decision.AdoptFlightIds = adopt;
            decision.ExcludedPieces = excludedInTaken.Count;
            return decision;
        }

        /// <summary>
        /// The flightIDs that name the route's own transport in a docked composite: the root part
        /// of every source recording's vessel snapshots (the end snapshot's root is the
        /// transport's pre-dock root, which an undock restores) and a start-docked origin proof's
        /// transport root. Roots that are one of the route's <paramref name="endpoints"/> are
        /// dropped (a snapshot taken while docked can be rooted at the station).
        /// <see cref="DecideCapture"/> never leaves an endpoint's own piece out anyway. These
        /// are the flightIDs the recordings captured, so they name the craft that flew the
        /// recording; a vessel Parsek spawned from a recording gets fresh part flightIDs
        /// (<c>VesselSpawner.RegenerateVesselIdentity</c>) and is just another docked ship here.
        /// </summary>
        internal static HashSet<uint> CollectTransportRootFlightIds(
            IEnumerable<Recording> sourceRecordings, IEnumerable<RouteEndpoint> endpoints)
        {
            var roots = new HashSet<uint>();
            if (sourceRecordings == null) return roots;
            foreach (Recording rec in sourceRecordings)
            {
                if (rec == null) continue;
                AddSnapshotRoot(rec.VesselSnapshot, roots);
                AddSnapshotRoot(rec.GhostVisualSnapshot, roots);
                uint proofRoot = rec.RouteOriginProof != null
                    ? rec.RouteOriginProof.StartDockedTransportRootPartUId : 0u;
                if (proofRoot != 0u) roots.Add(proofRoot);
            }
            if (endpoints != null)
            {
                foreach (RouteEndpoint ep in endpoints)
                    if (ep.RootPartUId != 0u) roots.Remove(ep.RootPartUId);
            }
            return roots;
        }

        /// <summary>The root part flightID (<c>uid</c> of the <c>root</c>-indexed PART) of a
        /// VESSEL snapshot, added when readable.</summary>
        private static void AddSnapshotRoot(ConfigNode vesselNode, HashSet<uint> roots)
        {
            if (vesselNode == null) return;
            ConfigNode[] partNodes = vesselNode.GetNodes("PART");
            if (partNodes == null || partNodes.Length == 0) return;
            int rootIndex = 0;
            string rootStr = vesselNode.GetValue("root");
            if (!string.IsNullOrEmpty(rootStr)
                && !int.TryParse(rootStr, NumberStyles.Integer, IC, out rootIndex))
            {
                return;
            }
            if (rootIndex < 0 || rootIndex >= partNodes.Length) return;
            if (uint.TryParse(partNodes[rootIndex].GetValue("uid"), NumberStyles.Integer, IC, out uint uid)
                && uid != 0u)
            {
                roots.Add(uid);
            }
        }

        /// <summary>
        /// Live entry point (the Logistics window's Update parts): adopts every resolvable
        /// endpoint's current parts at the current UT. Resolution is
        /// <see cref="RouteEndpointResolver.TryResolveEndpoint"/>, the same lookup the deliveries
        /// use; the parts are read from the store the writers use
        /// (<see cref="RouteOrchestrator.EndpointStoreIsLiveParts(Vessel)"/>); the recorded sets
        /// and the transport roots come from the route's source recordings.
        /// </summary>
        internal static AdoptionResult AdoptCurrentParts(Route route)
        {
            return RunLive(route, apply: true);
        }

        /// <summary>
        /// Live dry run of <see cref="AdoptCurrentParts(Route)"/> for the confirm dialog (owner
        /// request 2026-12-12: list what a press would change before it changes it): the same
        /// endpoint resolution, decision and before / after scope reads, but nothing is stored
        /// (<see cref="Route.AdoptedEndpointParts"/> untouched, no route event, no screen
        /// message). The dialog's Update runs <see cref="AdoptCurrentParts(Route)"/> again, so
        /// the applied change is the world at that moment, never this preview replayed.
        /// </summary>
        internal static AdoptionResult PreviewCurrentParts(Route route)
        {
            return RunLive(route, apply: false);
        }

        private static AdoptionResult RunLive(Route route, bool apply)
        {
            List<Recording> sources = route != null ? ResolveSourceRecordings(route) : new List<Recording>();
            double ut = ReadUniversalTime();
            Func<RouteEndpoint, HashSet<uint>> recorded = ep => CollectRecordedEndpointPartPids(sources, ep, out _);
            HashSet<uint> transportRoots = route != null
                ? CollectTransportRootFlightIds(sources, CurrentBindings(route)) : null;
            if (!apply)
                return PreviewCurrentParts(route, ut, TryCaptureLive, recorded, transportRoots);
            AdoptionResult result = AdoptCurrentParts(route, ut, TryCaptureLive, recorded, transportRoots);
            AnnounceDepotChange(route, ut, result);
            return result;
        }

        /// <summary>
        /// The press's outcome for the player (owner request 2026-12-12): writes one
        /// <see cref="RouteEventType.RouteDepotConfigurationUpdated"/> row to the route event
        /// log when the press changed the parts the endpoints use (the Route History shows it;
        /// a press that only stored a different adoption writes none),
        /// posts one screen message on every press, changed or not (the owner asked for a
        /// notification on the press itself; a stored-only press says the configuration was
        /// recorded), and logs one Info line with the change. Returns
        /// the message posted; null for a null route or result.
        /// </summary>
        internal static string AnnounceDepotChange(Route route, double ut, AdoptionResult result)
        {
            if (route == null || result == null)
                return null;
            RouteDepotConfigurationChange.Normalize(result.Change);
            RouteEvent row = BuildDepotChangeEvent(route.Id, ut, result.Change);
            if (row != null)
                RouteEventLog.Add(row);
            string message = RouteDepotConfigurationChange.FormatScreenMessage(
                route.Name, result.Change, result.AdoptedCount > 0, result.AdoptionsChanged);
            ParsekLog.Info(Tag, FormatDepotChangeLine(route, ut, result, row != null));
            ParsekLog.ScreenMessage(message, 6f);
            return message;
        }

        /// <summary>
        /// The route event a changed press writes (null when nothing changed or the route has
        /// no id): route-level (no cycle, no stop), carrying the counts and deltas in its sparse
        /// depot keys.
        /// </summary>
        internal static RouteEvent BuildDepotChangeEvent(string routeId, double ut, DepotConfigurationChange change)
        {
            if (string.IsNullOrEmpty(routeId) || change == null || !change.Changed)
                return null;
            if (double.IsNaN(ut) || double.IsInfinity(ut))
                ut = 0.0;
            return new RouteEvent
            {
                Type = RouteEventType.RouteDepotConfigurationUpdated,
                UT = ut,
                RouteId = routeId,
                RouteDepotPartsAdded = change.PartsAdded,
                RouteDepotPartsRemoved = change.PartsRemoved,
                RouteDepotCapacityDelta = change.ResourceCapacityDelta.Count > 0
                    ? new Dictionary<string, double>(change.ResourceCapacityDelta, StringComparer.Ordinal)
                    : null,
                RouteDepotInventorySlotDelta = change.InventorySlotDelta,
                RouteDepotInventoryVolumeDelta = change.InventoryVolumeDelta,
            };
        }

        /// <summary>
        /// <c>Depot configuration change: route=X ut=U changed=true partsAdded=2 partsRemoved=0
        /// capacity=[LiquidFuel:+360,Oxidizer:+440] inventorySlots=+2 inventoryVolume=+600
        /// rowWritten=true adoptionsChanged=true [origin:+0/-0; stop1:+2/-0]</c>, the per-endpoint added / removed
        /// counts for every adopted endpoint (stops 1-based).
        /// </summary>
        internal static string FormatDepotChangeLine(Route route, double ut, AdoptionResult result, bool rowWritten)
        {
            var sb = new StringBuilder();
            int listed = 0;
            for (int i = 0; i < result.Endpoints.Count; i++)
            {
                EndpointAdoptionResult e = result.Endpoints[i];
                if (!e.Adopted) continue;
                if (listed++ > 0) sb.Append("; ");
                sb.Append(e.IsOrigin ? "origin" : "stop" + (e.StopIndex + 1).ToString(IC))
                    .Append(":+").Append(e.PartsAdded.ToString(IC))
                    .Append("/-").Append(e.PartsRemoved.ToString(IC));
            }
            return "Depot configuration change: route=" + RouteIds.Short(route)
                + " ut=" + ut.ToString("R", IC)
                + " " + RouteDepotConfigurationChange.FormatLogBody(result.Change)
                + " rowWritten=" + (rowWritten ? "true" : "false")
                + " adoptionsChanged=" + (result.AdoptionsChanged ? "true" : "false")
                + " [" + sb + "]";
        }

        /// <summary>The confirm dialog's line when the preview changes nothing and at least
        /// one endpoint was read.</summary>
        internal const string ConfirmNothingLine = "Nothing would change: no new modules are docked.";

        /// <summary>The confirm dialog's line when the preview could update no endpoint.</summary>
        internal const string ConfirmNoEndpointLine = "Nothing would change: no endpoint could be updated.";

        /// <summary>The confirm dialog's line when the press moves no part but would store a
        /// different adoption (<see cref="AdoptionResult.AdoptionsChanged"/>).</summary>
        internal const string ConfirmRecordOnlyLine =
            "No storage changes now; Update records the modules docked now as the depot configuration, so ships docked later stay out.";

        /// <summary>The confirm dialog's closing hint under a list that changes something.</summary>
        internal const string ConfirmVisitorHint = "Smaller docked ships are added too: undock visiting ships first.";

        /// <summary>
        /// The body of the Add docked modules confirm dialog over a
        /// <see cref="PreviewCurrentParts(Route)"/> result (owner request 2026-12-12: list what a
        /// press would add, the storage and volume first of all). A preview that changes
        /// something:
        /// <code>
        /// Update the depot configuration of 'Fuel run'?
        ///
        /// Fuel Rover 1: +2 parts
        ///   LiquidFuel +360, Oxidizer +440, inventory +2 slots +600 L
        /// Station: +1 part
        ///   no storage
        /// Total: +3 parts
        ///   LiquidFuel +360, Oxidizer +440, inventory +2 slots +600 L
        ///
        /// Stop 2: not found
        ///
        /// Smaller docked ships are added too: undock visiting ships first.
        /// </code>
        /// One block per endpoint that changes, a Total block only when more than one does, the
        /// endpoints that were not updated (not found, refused) after them. A preview that moves
        /// no part but would store a different adoption (<see cref="WouldUpdate"/> without a
        /// change) asks the same question over <see cref="ConfirmRecordOnlyLine"/> in place of
        /// the blocks. A preview that would do neither opens with
        /// <see cref="ConfirmNothingLine"/> (or <see cref="ConfirmNoEndpointLine"/> when no
        /// endpoint was updated) and lists the endpoints not updated. Pure.
        /// </summary>
        internal static string FormatConfirmBody(string routeName, AdoptionResult preview)
        {
            var sb = new StringBuilder();
            bool changed = preview != null && preview.Change.Changed;
            bool update = WouldUpdate(preview);
            if (!update)
            {
                sb.Append(preview != null && preview.AdoptedCount > 0 ? ConfirmNothingLine : ConfirmNoEndpointLine);
            }
            else if (!changed)
            {
                sb.Append(string.IsNullOrEmpty(routeName)
                    ? "Update the depot configuration?"
                    : "Update the depot configuration of '" + routeName + "'?");
                sb.Append("\n\n").Append(ConfirmRecordOnlyLine);
            }
            else
            {
                sb.Append(string.IsNullOrEmpty(routeName)
                    ? "Update the depot configuration?"
                    : "Update the depot configuration of '" + routeName + "'?");
                sb.Append('\n');
                int changedEndpoints = 0;
                for (int i = 0; i < preview.Endpoints.Count; i++)
                {
                    EndpointAdoptionResult e = preview.Endpoints[i];
                    if (!e.Adopted || e.Change == null || !e.Change.Changed) continue;
                    AppendChangeBlock(sb, EndpointLabel(e), e.Change);
                    changedEndpoints++;
                }
                if (changedEndpoints > 1)
                    AppendChangeBlock(sb, "Total", preview.Change);
            }

            bool skippedHeader = false;
            if (preview != null)
            {
                for (int i = 0; i < preview.Endpoints.Count; i++)
                {
                    EndpointAdoptionResult e = preview.Endpoints[i];
                    if (e.Adopted) continue;
                    if (!skippedHeader)
                    {
                        sb.Append('\n');
                        skippedHeader = true;
                    }
                    sb.Append('\n').Append(EndpointLabel(e)).Append(": ").Append(NotUpdatedPhrase(e));
                }
            }

            if (update)
                sb.Append("\n\n").Append(ConfirmVisitorHint);
            return sb.ToString();
        }

        /// <summary>
        /// True when the confirm dialog offers Update: the press would change the parts the
        /// endpoints use (<see cref="AdoptionResult.Change"/>) or store a different adoption
        /// (<see cref="AdoptionResult.AdoptionsChanged"/>) for at least one endpoint it read. A
        /// press that reads no endpoint would only prune entries no endpoint names, which the
        /// scope never consults; that stays Close-only (the next press that reads an endpoint
        /// prunes them). Pure.
        /// </summary>
        internal static bool WouldUpdate(AdoptionResult preview)
        {
            return preview != null
                && (preview.Change.Changed || (preview.AdoptionsChanged && preview.AdoptedCount > 0));
        }

        private static void AppendChangeBlock(StringBuilder sb, string label, DepotConfigurationChange change)
        {
            sb.Append('\n').Append(label).Append(": ")
                .Append(RouteDepotConfigurationChange.FormatPartCounts(change));
            sb.Append("\n  ").Append(RouteDepotConfigurationChange.FormatStorageDetails(change) ?? "no storage");
        }

        /// <summary>The endpoint's vessel name when it was read, else <c>Origin</c> /
        /// <c>Stop N</c> (1-based).</summary>
        internal static string EndpointLabel(EndpointAdoptionResult e)
        {
            if (!string.IsNullOrEmpty(e.VesselName))
                return e.VesselName;
            return e.IsOrigin ? "Origin" : "Stop " + (e.StopIndex + 1).ToString(IC);
        }

        /// <summary>Why an endpoint is not updated, in a few words: <c>not found</c>,
        /// <c>no parts could be read</c>, <c>skipped, its own parts are not aboard</c>,
        /// <c>skipped, its own parts are unknown</c>.</summary>
        internal static string NotUpdatedPhrase(EndpointAdoptionResult e)
        {
            switch (e.Reason)
            {
                case RefusedNoReadableParts: return "no parts could be read";
                case RefusedEndpointNotAboard: return "skipped, its own parts are not aboard";
                case RefusedOwnPartsUnknown: return "skipped, its own parts are unknown";
                default: return "not found";
            }
        }

        /// <summary>
        /// The action. For the origin (unless the route has no physical origin: KSC or harvest)
        /// and every stop, in that order: capture the endpoint through
        /// <paramref name="capture"/>, decide what it may adopt (<see cref="DecideCapture"/>,
        /// against the binding the route holds AFTER the capture, since a resolution can rebind
        /// it; <paramref name="recordedPartPids"/> supplies each endpoint's recorded set), and
        /// replace any adoption for that binding. An endpoint that does not resolve or is refused
        /// keeps whatever adoption it had. Entries whose binding no current endpoint matches are
        /// pruned. Logs one Info line with the per-endpoint counts. Never throws on a null route
        /// or capture.
        /// </summary>
        internal static AdoptionResult AdoptCurrentParts(
            Route route,
            double ut,
            EndpointPartCapture capture,
            Func<RouteEndpoint, HashSet<uint>> recordedPartPids = null,
            ICollection<uint> transportRootFlightIds = null)
        {
            return Run(route, ut, capture, recordedPartPids, transportRootFlightIds, apply: true);
        }

        /// <summary>
        /// The dry run of <see cref="AdoptCurrentParts(Route, double, EndpointPartCapture, Func{RouteEndpoint, HashSet{uint}}, ICollection{uint})"/>:
        /// every step the action takes, over a working copy of the route's adoptions, with the
        /// result it would return (<see cref="AdoptionResult.IsPreview"/> set), but the route's
        /// <see cref="Route.AdoptedEndpointParts"/> is never assigned. Logs one Verbose line.
        /// </summary>
        internal static AdoptionResult PreviewCurrentParts(
            Route route,
            double ut,
            EndpointPartCapture capture,
            Func<RouteEndpoint, HashSet<uint>> recordedPartPids = null,
            ICollection<uint> transportRootFlightIds = null)
        {
            return Run(route, ut, capture, recordedPartPids, transportRootFlightIds, apply: false);
        }

        private static AdoptionResult Run(
            Route route,
            double ut,
            EndpointPartCapture capture,
            Func<RouteEndpoint, HashSet<uint>> recordedPartPids,
            ICollection<uint> transportRootFlightIds,
            bool apply)
        {
            var result = new AdoptionResult { IsPreview = !apply };
            if (route == null || capture == null)
            {
                ParsekLog.Verbose(Tag, (apply ? "Endpoint part adoption" : "Endpoint part adoption preview")
                    + " skipped: "
                    + (route == null ? "no route" : "no capture for route=" + RouteIds.Short(route)));
                return result;
            }

            var entries = route.AdoptedEndpointParts != null
                ? new List<RouteEndpointAdoptedParts>(route.AdoptedEndpointParts)
                : new List<RouteEndpointAdoptedParts>();

            if (HasPhysicalOrigin(route))
                AdoptOne(route, -1, ut, capture, recordedPartPids, transportRootFlightIds, entries, result);
            if (route.Stops != null)
            {
                for (int s = 0; s < route.Stops.Count; s++)
                {
                    if (route.Stops[s] == null) continue;
                    AdoptOne(route, s, ut, capture, recordedPartPids, transportRootFlightIds, entries, result);
                }
            }

            // Prune entries no current endpoint binding names (left behind by a transfer).
            List<RouteEndpoint> bindings = CurrentBindings(route);
            for (int i = entries.Count - 1; i >= 0; i--)
            {
                RouteEndpointAdoptedParts entry = entries[i];
                bool named = false;
                if (entry?.PartFlightIds != null && entry.PartFlightIds.Count > 0)
                {
                    for (int b = 0; b < bindings.Count && !named; b++)
                        named = BindingMatches(entry, bindings[b]);
                }
                if (named) continue;
                entries.RemoveAt(i);
                result.PrunedCount++;
            }

            RouteDepotConfigurationChange.Normalize(result.Change);
            result.AdoptionsChanged = AdoptionsDiffer(route.AdoptedEndpointParts, entries);
            if (!apply)
            {
                // The working copy is dropped: the route keeps the adoptions it had.
                ParsekLog.Verbose(Tag, FormatAdoptionLine(route, ut, result));
                return result;
            }
            route.AdoptedEndpointParts = entries.Count > 0 ? entries : null;
            ParsekLog.Info(Tag, FormatAdoptionLine(route, ut, result));
            return result;
        }

        /// <summary>
        /// True when the two adoption lists do not hold the same entries, in any order: same
        /// count, and every entry of <paramref name="after"/> pairs with one of
        /// <paramref name="before"/> on its binding (root part flightID, vessel persistentId,
        /// normalized launch guid) and its part set. <see cref="RouteEndpointAdoptedParts.AdoptedUT"/>
        /// is ignored: a press that re-adopts the same parts stores nothing new. A null list
        /// equals an empty one. Pure.
        /// </summary>
        internal static bool AdoptionsDiffer(
            IReadOnlyList<RouteEndpointAdoptedParts> before, IReadOnlyList<RouteEndpointAdoptedParts> after)
        {
            int beforeCount = before?.Count ?? 0;
            int afterCount = after?.Count ?? 0;
            if (beforeCount != afterCount) return true;
            if (afterCount == 0) return false;
            var used = new bool[beforeCount];
            for (int a = 0; a < afterCount; a++)
            {
                bool paired = false;
                for (int b = 0; b < beforeCount && !paired; b++)
                {
                    if (used[b] || !SameAdoption(after[a], before[b])) continue;
                    used[b] = true;
                    paired = true;
                }
                if (!paired) return true;
            }
            return false;
        }

        private static bool SameAdoption(RouteEndpointAdoptedParts x, RouteEndpointAdoptedParts y)
        {
            if (x == null || y == null) return x == null && y == null;
            if (x.EndpointRootPartUId != y.EndpointRootPartUId
                || x.EndpointVesselPersistentId != y.EndpointVesselPersistentId
                || !string.Equals(VesselLaunchIdentity.NormalizeGuid(x.EndpointLaunchGuid),
                    VesselLaunchIdentity.NormalizeGuid(y.EndpointLaunchGuid), StringComparison.Ordinal))
            {
                return false;
            }
            int xCount = x.PartFlightIds?.Count ?? 0;
            int yCount = y.PartFlightIds?.Count ?? 0;
            if (xCount != yCount) return false;
            return xCount == 0 || x.PartFlightIds.SetEquals(y.PartFlightIds);
        }

        /// <param name="stopIndex">-1 for the origin.</param>
        private static void AdoptOne(
            Route route, int stopIndex, double ut, EndpointPartCapture capture,
            Func<RouteEndpoint, HashSet<uint>> recordedPartPids, ICollection<uint> transportRootFlightIds,
            List<RouteEndpointAdoptedParts> entries, AdoptionResult result)
        {
            bool isOrigin = stopIndex < 0;
            RouteEndpoint before = BindingAt(route, stopIndex);
            var item = new EndpointAdoptionResult
            {
                IsOrigin = isOrigin,
                StopIndex = stopIndex,
                PreviousPartCount = -1,
            };

            bool resolved = capture(before, out CapturedVessel vessel, out string reason);
            item.VesselName = vessel?.Name;

            // The resolution may have rebound the endpoint; the adoption belongs to the binding
            // the route holds now.
            RouteEndpoint after = BindingAt(route, stopIndex);
            int existing = FindEntryIndex(entries, after);
            if (existing >= 0)
                item.PreviousPartCount = entries[existing].PartFlightIds?.Count ?? 0;

            if (!resolved || vessel == null)
            {
                item.Reason = string.IsNullOrEmpty(reason) ? "unresolved" : reason;
                result.UnresolvedCount++;
                result.Endpoints.Add(item);
                return;
            }
            if (after.RootPartUId == 0u && after.VesselPersistentId == 0u)
            {
                item.Reason = "no-endpoint-identity";
                result.UnresolvedCount++;
                result.Endpoints.Add(item);
                return;
            }

            // The other endpoints of this route, as the scope resolves their own pieces.
            var others = new List<OwnPartSets>();
            int lastStop = route.Stops != null ? route.Stops.Count - 1 : -1;
            for (int idx = HasPhysicalOrigin(route) ? -1 : 0; idx <= lastStop; idx++)
            {
                if (idx == stopIndex) continue;
                if (idx >= 0 && route.Stops[idx] == null) continue;
                others.Add(SetsFor(BindingAt(route, idx), entries, recordedPartPids));
            }

            CaptureDecision decision = DecideCapture(vessel.Parts, vessel.Nodes,
                SetsFor(after, entries, recordedPartPids), others, transportRootFlightIds);
            HashSet<uint> ids = decision.AdoptFlightIds;
            if (ids == null || ids.Count == 0)
            {
                item.Reason = decision.Refusal ?? RefusedNoReadableParts;
                if (item.Reason == RefusedNoReadableParts)
                {
                    result.UnresolvedCount++;
                }
                else
                {
                    item.Refused = true;
                    result.RefusedCount++;
                }
                result.Endpoints.Add(item);
                return;
            }

            var endpointChange = new DepotConfigurationChange();
            AccumulateEndpointChange(route, after, vessel, ids, recordedPartPids, endpointChange,
                out item.PartsAdded, out item.PartsRemoved);
            RouteDepotConfigurationChange.AddTo(result.Change, endpointChange);
            RouteDepotConfigurationChange.Normalize(endpointChange);
            item.Change = endpointChange;

            var entry = new RouteEndpointAdoptedParts
            {
                EndpointRootPartUId = after.RootPartUId,
                EndpointVesselPersistentId = after.VesselPersistentId,
                EndpointLaunchGuid = VesselLaunchIdentity.NormalizeGuid(after.LaunchGuid),
                AdoptedUT = ut,
                PartFlightIds = ids,
            };
            // Replace every entry for this binding (there is at most one unless a save was
            // hand-edited).
            for (int i = entries.Count - 1; i >= 0; i--)
            {
                if (BindingMatches(entries[i], after))
                    entries.RemoveAt(i);
            }
            entries.Add(entry);

            item.Adopted = true;
            item.PartCount = ids.Count;
            item.ExcludedPieces = decision.ExcludedPieces;
            item.OwnPartCount = decision.OwnPartCount;
            item.LeftOutClusterSizes = decision.LeftOutClusterSizes;
            result.AdoptedCount++;
            result.Endpoints.Add(item);
        }

        /// <summary>
        /// The endpoint's change: the parts the scope admitted over the captured vessel before
        /// the press (the route's stored adoption for the binding, else the recorded set, as
        /// <see cref="RouteEndpointPartScope.ResolveOwnPartSets"/> reads them) against the parts
        /// it admits with the new adoption, both through
        /// <see cref="RouteEndpointPartScope.SelectOwnParts(IReadOnlyList{PartRecord}, IReadOnlyList{DockNodeRecord}, uint, ICollection{uint}, ICollection{uint}, out Outcome, out int, out int)"/>,
        /// the selection the deliveries, capacity reads and debits run.
        /// </summary>
        private static void AccumulateEndpointChange(
            Route route, RouteEndpoint binding, CapturedVessel vessel, HashSet<uint> adoptedIds,
            Func<RouteEndpoint, HashSet<uint>> recordedPartPids, DepotConfigurationChange change,
            out int added, out int removed)
        {
            OwnPartSets beforeSets = SetsFor(binding, route.AdoptedEndpointParts, recordedPartPids);
            bool[] beforeMask = SelectOwnParts(vessel.Parts, vessel.Nodes, binding.RootPartUId,
                beforeSets.RecordedPartPids, beforeSets.AdoptedPartFlightIds, out _, out _, out _);
            bool[] afterMask = SelectOwnParts(vessel.Parts, vessel.Nodes, binding.RootPartUId,
                null, adoptedIds, out _, out _, out _);
            RouteDepotConfigurationChange.AccumulateEndpoint(change, vessel.Parts?.Count ?? 0,
                beforeMask, afterMask, vessel.Capacities, out added, out removed);
        }

        private static RouteEndpoint BindingAt(Route route, int stopIndex)
        {
            return stopIndex < 0 ? route.Origin : route.Stops[stopIndex].Endpoint;
        }

        /// <summary>An endpoint's own-part sets as the scope reads them: its root, its adoption
        /// in <paramref name="entries"/> (this call's working copy), else its recorded set.</summary>
        private static OwnPartSets SetsFor(
            RouteEndpoint endpoint, List<RouteEndpointAdoptedParts> entries,
            Func<RouteEndpoint, HashSet<uint>> recordedPartPids)
        {
            HashSet<uint> adopted = FindAdopted(entries, endpoint);
            return new OwnPartSets
            {
                RootPartUId = endpoint.RootPartUId,
                AdoptedPartFlightIds = adopted,
                RecordedPartPids = adopted == null && recordedPartPids != null
                    ? recordedPartPids(endpoint) : null,
            };
        }

        private static int FindEntryIndex(List<RouteEndpointAdoptedParts> entries, RouteEndpoint endpoint)
        {
            for (int i = 0; i < entries.Count; i++)
            {
                if (entries[i]?.PartFlightIds != null && BindingMatches(entries[i], endpoint))
                    return i;
            }
            return -1;
        }

        /// <summary>KSC and harvest routes carry a display-only origin with no vessel.</summary>
        private static bool HasPhysicalOrigin(Route route)
        {
            return !route.IsKscOrigin && !route.IsHarvestOrigin;
        }

        private static List<RouteEndpoint> CurrentBindings(Route route)
        {
            var bindings = new List<RouteEndpoint>();
            if (HasPhysicalOrigin(route)) bindings.Add(route.Origin);
            if (route.Stops != null)
            {
                for (int s = 0; s < route.Stops.Count; s++)
                    if (route.Stops[s] != null) bindings.Add(route.Stops[s].Endpoint);
            }
            return bindings;
        }

        /// <summary>
        /// The one Info line per adoption:
        /// <c>Endpoint part adoption: route=X ut=U endpoints=N adopted=A refused=R unresolved=M
        /// pruned=P [origin:'Depot' parts=12 prev=none; stop1:'Station' parts=31 prev=28
        /// excluded=1; stop2:'Lander' parts=3 prev=none leftOut=31 own=3;
        /// stop3:'Station' refused=endpoint-not-aboard kept=5; stop4:unresolved('reason')
        /// kept=4]</c>. Stop numbers are 1-based; <c>kept=K</c> names a refused or unreached
        /// endpoint's surviving adoption; <c>excluded=E</c> the docked pieces left out of a taken
        /// cluster (another endpoint's, the route's transport); <c>leftOut=</c> the part count
        /// of each foreign cluster left out for not being smaller than the endpoint's own
        /// pieces, whose part count <c>own=</c> follows.
        /// </summary>
        internal static string FormatAdoptionLine(Route route, double ut, AdoptionResult result)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < result.Endpoints.Count; i++)
            {
                EndpointAdoptionResult e = result.Endpoints[i];
                if (i > 0) sb.Append("; ");
                sb.Append(e.IsOrigin ? "origin" : "stop" + (e.StopIndex + 1).ToString(IC)).Append(':');
                if (e.Adopted)
                {
                    sb.Append('\'').Append(e.VesselName ?? "<unnamed>").Append('\'')
                        .Append(" parts=").Append(e.PartCount.ToString(IC))
                        .Append(" prev=").Append(e.PreviousPartCount < 0
                            ? "none" : e.PreviousPartCount.ToString(IC));
                    if (e.ExcludedPieces > 0)
                        sb.Append(" excluded=").Append(e.ExcludedPieces.ToString(IC));
                    if (e.LeftOutClusterSizes != null && e.LeftOutClusterSizes.Count > 0)
                    {
                        sb.Append(" leftOut=");
                        for (int c = 0; c < e.LeftOutClusterSizes.Count; c++)
                        {
                            if (c > 0) sb.Append(',');
                            sb.Append(e.LeftOutClusterSizes[c].ToString(IC));
                        }
                        sb.Append(" own=").Append(e.OwnPartCount.ToString(IC));
                    }
                    continue;
                }
                if (e.Refused)
                {
                    sb.Append('\'').Append(e.VesselName ?? "<unnamed>").Append('\'')
                        .Append(" refused=").Append(e.Reason ?? string.Empty);
                }
                else
                {
                    sb.Append("unresolved('").Append(e.Reason ?? string.Empty).Append("')");
                }
                if (e.PreviousPartCount >= 0)
                    sb.Append(" kept=").Append(e.PreviousPartCount.ToString(IC));
            }
            return (result.IsPreview ? "Endpoint part adoption preview: route=" : "Endpoint part adoption: route=")
                + RouteIds.Short(route)
                + " ut=" + ut.ToString("R", IC)
                + " endpoints=" + result.Endpoints.Count.ToString(IC)
                + " adopted=" + result.AdoptedCount.ToString(IC)
                + " refused=" + result.RefusedCount.ToString(IC)
                + " unresolved=" + result.UnresolvedCount.ToString(IC)
                + " pruned=" + result.PrunedCount.ToString(IC)
                + " adoptionsChanged=" + (result.AdoptionsChanged ? "true" : "false")
                + " [" + sb + "]"
                + (result.IsPreview
                    ? " - preview only, nothing stored"
                    : " - deliveries, capacity and debits now treat every adopted part as the endpoint's own");
        }

        // ------------------------------------------------------------------
        // Live capture
        // ------------------------------------------------------------------

        /// <summary>
        /// Resolves <paramref name="endpoint"/> the way the deliveries do and reads the vessel's
        /// part and dock-node records from the branch the writers use (live parts when loaded,
        /// the proto snapshot otherwise). NoInlining keeps the stock reads out of the pure
        /// action's JIT.
        /// </summary>
        [System.Runtime.CompilerServices.MethodImpl(
            System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static bool TryCaptureLive(RouteEndpoint endpoint, out CapturedVessel captured, out string reason)
        {
            captured = null;
            try
            {
                if (!RouteEndpointResolver.TryResolveEndpoint(endpoint, out Vessel vessel, out reason)
                    || vessel == null)
                {
                    if (string.IsNullOrEmpty(reason)) reason = "unresolved";
                    return false;
                }
                bool isLoaded = RouteOrchestrator.EndpointStoreIsLiveParts(vessel);
                if (!TryBuildRecords(vessel, isLoaded, out List<PartRecord> parts, out List<DockNodeRecord> nodes))
                {
                    parts = new List<PartRecord>();
                    nodes = new List<DockNodeRecord>();
                }
                captured = new CapturedVessel
                {
                    Name = vessel.vesselName,
                    Parts = parts,
                    Nodes = nodes,
                    Capacities = ReadPartCapacities(vessel, isLoaded, parts.Count),
                };
                reason = null;
                return true;
            }
            catch (Exception ex)
            {
                reason = "threw-" + ex.GetType().Name;
                return false;
            }
        }

        /// <summary>
        /// What each part stores, in the order <see cref="RouteEndpointPartScope.TryBuildRecords"/>
        /// reads the parts on the same branch: live parts when loaded (resource maxAmount, the
        /// inventory modules' slots and volume limit), the proto snapshot otherwise (the
        /// persisted resource maxAmount; slots from the module's persisted
        /// <c>InventorySlots</c>, else the prefab's; the volume limit from the prefab, since
        /// stock never persists it). Null when the read throws (the press then counts parts
        /// only, logged).
        /// </summary>
        [System.Runtime.CompilerServices.MethodImpl(
            System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static List<PartStorageCapacity> ReadPartCapacities(Vessel vessel, bool isLoaded, int count)
        {
            var list = new List<PartStorageCapacity>(count);
            try
            {
                for (int i = 0; i < count; i++)
                {
                    if (isLoaded)
                    {
                        Part p = vessel.parts != null && i < vessel.parts.Count ? vessel.parts[i] : null;
                        list.Add(ReadLoadedCapacity(p));
                    }
                    else
                    {
                        List<ProtoPartSnapshot> protoParts = vessel.protoVessel?.protoPartSnapshots;
                        ProtoPartSnapshot pps = protoParts != null && i < protoParts.Count ? protoParts[i] : null;
                        list.Add(ReadUnloadedCapacity(pps));
                    }
                }
            }
            catch (Exception ex)
            {
                ParsekLog.Verbose(Tag, "Endpoint part adoption: part capacity read threw "
                    + ex.GetType().Name + ": " + ex.Message + " vessel='" + (vessel?.vesselName ?? "<none>")
                    + "' path=" + (isLoaded ? "loaded" : "unloaded") + " - counting parts only");
                return null;
            }
            return list;
        }

        private static PartStorageCapacity ReadLoadedCapacity(Part p)
        {
            var cap = new PartStorageCapacity();
            if (p == null) return cap;
            if (p.Resources != null)
            {
                for (int r = 0; r < p.Resources.Count; r++)
                {
                    PartResource pr = p.Resources[r];
                    if (pr == null || string.IsNullOrEmpty(pr.resourceName)) continue;
                    AddResourceMax(cap, pr.resourceName, pr.maxAmount);
                }
            }
            if (p.Modules != null)
            {
                for (int m = 0; m < p.Modules.Count; m++)
                {
                    if (!(p.Modules[m] is ModuleInventoryPart inventory)) continue;
                    cap.InventorySlots += Math.Max(0, inventory.InventorySlots);
                    if (inventory.packedVolumeLimit > 0f)
                        cap.InventoryVolumeLitres += inventory.packedVolumeLimit;
                }
            }
            return cap;
        }

        private static PartStorageCapacity ReadUnloadedCapacity(ProtoPartSnapshot pps)
        {
            var cap = new PartStorageCapacity();
            if (pps == null) return cap;
            if (pps.resources != null)
            {
                for (int r = 0; r < pps.resources.Count; r++)
                {
                    ProtoPartResourceSnapshot prs = pps.resources[r];
                    if (prs == null || string.IsNullOrEmpty(prs.resourceName)) continue;
                    AddResourceMax(cap, prs.resourceName, prs.maxAmount);
                }
            }
            if (pps.modules == null) return cap;
            Part prefab = null;
            bool prefabRead = false;
            for (int m = 0; m < pps.modules.Count; m++)
            {
                ProtoPartModuleSnapshot module = pps.modules[m];
                if (module == null || module.moduleName != "ModuleInventoryPart") continue;
                if (!prefabRead)
                {
                    prefabRead = true;
                    AvailablePart info = pps.partInfo ?? PartLoader.getPartInfoByName(pps.partName);
                    prefab = info != null ? info.partPrefab : null;
                }
                ModuleInventoryPart prefabModule = null;
                if (prefab != null && prefab.Modules != null)
                {
                    prefabModule = m < prefab.Modules.Count ? prefab.Modules[m] as ModuleInventoryPart : null;
                    if (prefabModule == null)
                        prefabModule = prefab.FindModuleImplementing<ModuleInventoryPart>();
                }
                if (LiveDeliveryCapacityProbe.TryGetPersistedSlotCount(module.moduleValues, out int slots))
                    cap.InventorySlots += slots;
                else if (prefabModule != null)
                    cap.InventorySlots += Math.Max(0, prefabModule.InventorySlots);
                if (prefabModule != null && prefabModule.packedVolumeLimit > 0f)
                    cap.InventoryVolumeLitres += prefabModule.packedVolumeLimit;
            }
            return cap;
        }

        private static void AddResourceMax(PartStorageCapacity cap, string name, double maxAmount)
        {
            if (double.IsNaN(maxAmount) || double.IsInfinity(maxAmount) || maxAmount <= 0.0) return;
            if (cap.ResourceMax == null)
                cap.ResourceMax = new Dictionary<string, double>(StringComparer.Ordinal);
            cap.ResourceMax.TryGetValue(name, out double sum);
            cap.ResourceMax[name] = sum + maxAmount;
        }

        private static double ReadUniversalTime()
        {
            try
            {
                return Planetarium.GetUniversalTime();
            }
            catch
            {
                // Off-scene or mid-teardown: the UT is informational, the adoption still lands.
                return -1.0;
            }
        }
    }
}
