using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek.Logistics
{
    /// <summary>
    /// ENDPOINT TRANSFER (operator ruling 2026-09-04): "if the destination vessel is no
    /// longer there, but there is another vessel within 500 m, transfer the route to that
    /// endpoint." The owner lowered the radius to 100 m on 2026-12-13
    /// (<see cref="RouteOrchestrator.SurfaceProximityRadiusMeters"/>): a missing depot is
    /// replaced only by a vessel within 100 m of where it was.
    ///
    /// <para>Before this, <see cref="RouteEndpointResolver"/>'s SurfaceProximity step already
    /// DELIVERED into the nearby craft, but the substitution lived only in the log: the
    /// persisted <see cref="RouteStop.Endpoint"/> still named the vanished vessel, so every
    /// cycle re-resolved by position and the player was never told (todo entry
    /// ROUTE-DELIVERY-PROXIMITY-RETARGETS-ANY-NEARBY-VESSEL, measured by harness lane
    /// RVR-18). This class turns that substitution into a TRANSFER: the stop (or the origin)
    /// is REBOUND to the resolved vessel, so the next cycle resolves it by identity, the
    /// produced save names the new vessel, and one screen message announces the change.</para>
    ///
    /// <para>THE GUARD. The route's own transport - the vessel of the route's source
    /// recordings (<see cref="Route.SourceRefs"/>) - is excluded from the proximity candidate
    /// set. RVR-18 measured it as the runner-up at 16.42 m, and paying a route's own carrier
    /// is exactly the "a route paying itself" case the root-part step was introduced to
    /// prevent for origins. Comparison is <see cref="VesselLaunchIdentity"/>-shaped: pid match
    /// unless the launch guids conclusively differ.</para>
    ///
    /// <para>WHAT IS REBOUND, AND WHAT IS NOT. The identity fields move
    /// (<see cref="RouteEndpoint.VesselPersistentId"/>,
    /// <see cref="RouteEndpoint.RootPartUId"/> and
    /// <see cref="RouteEndpoint.LaunchGuid"/> - the latter two taken from the resolved vessel
    /// so the NEXT resolution wins at the launch-unique root-part step, and so that if it
    /// falls to the pid step that step is gated rather than bare). The POSITION fields (body /
    /// lat / lon / altitude / isSurface) stay as the historical dock anchor: they are what the
    /// 100 m radius is measured from, and moving the anchor onto each successive substitute
    /// would let a route walk across the landscape one transfer at a time. All three identity
    /// fields round-trip sparsely through <see cref="RouteNodeCodec.SerializeEndpoint"/>, so
    /// no schema generation moves.</para>
    ///
    /// <para>THE ONE CONSTRAINT WORTH KNOWING. Both halves - the guard and the rebind - need
    /// to know which route owns the endpoint, and the resolver is handed a COPY of the struct,
    /// so the way back is a value match over <c>RouteStore.CommittedRoutes</c>. A caller that
    /// re-resolved a STALE copy after a transfer would find no owner and therefore get no
    /// transport exclusion; every production caller reads <c>stop.Endpoint</c> /
    /// <c>route.Origin</c> at call time, which is also why a transfer announces itself exactly
    /// once per tick no matter how many sites resolve the same stop.</para>
    /// </summary>
    internal static class RouteEndpointTransfer
    {
        private const string Tag = "Route";
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        /// <summary>Which endpoint of a route a resolution was for; only the label differs.</summary>
        internal enum EndpointRole
        {
            Destination = 0,
            Pickup = 1,
            Origin = 2,
        }

        /// <summary>
        /// The launch-unique identity pair used for every vessel comparison here: a
        /// craft-baked <c>persistentId</c> plus KSP's per-launch <c>Vessel.id</c> guid when it
        /// is known. An unknown (null/empty) guid means "no evidence", never "differs" - the
        /// <see cref="VesselLaunchIdentity"/> contract.
        /// </summary>
        internal struct VesselIdentity
        {
            public uint Pid;
            public string LaunchGuid;
        }

        /// <summary>Outcome of <see cref="Evaluate"/>.</summary>
        internal enum TransferDecision
        {
            Keep = 0,
            Transfer = 1,
        }

        /// <summary>
        /// THE DECISION, and the only place it exists. Pure: given the identity the endpoint
        /// RECORDED and the identity of the vessel the resolver actually landed on, plus which
        /// step landed it, decide whether the persisted endpoint must be rebound.
        ///
        /// <para>Arms, in evaluation order:</para>
        /// <list type="bullet">
        /// <item>An unknown resolved pid is never a transfer - there is nothing to rebind to.</item>
        /// <item>The ROOT-PART step resolves the recorded identity BY identity, so whatever pid
        /// it lands on is the same physical vessel: never a transfer.</item>
        /// <item>The PID step returns the recorded pid by construction, so it is a transfer only
        /// when the launch guids CONCLUSIVELY differ - i.e. a different launch of the same craft
        /// file wearing the same baked pid. Since 2026-09-06 a <see cref="RouteEndpoint"/> DOES
        /// carry a launch guid where its stamping site could read one, so this arm is fed real
        /// evidence rather than a hardcoded null. It stays unreached from the RESOLVER, which
        /// now refuses a conclusively-different pid match at the step itself and falls through
        /// to proximity; the arm covers a future caller that reports a pid-step resolution
        /// here.</item>
        /// <item>The SURFACE-PROXIMITY step is positional, so any vessel that is not the recorded
        /// one is a transfer. Same pid with guids that do not conclusively differ is the ordinary
        /// "the depot drifted a few metres" case and stays a Keep.</item>
        /// </list>
        /// </summary>
        internal static TransferDecision Evaluate(
            uint recordedPid,
            string recordedLaunchGuid,
            uint resolvedPid,
            string resolvedLaunchGuid,
            RouteEndpointResolver.EndpointResolutionStep step,
            out string reason)
        {
            if (resolvedPid == 0u)
            {
                reason = "resolved-pid-unknown";
                return TransferDecision.Keep;
            }

            if (step == RouteEndpointResolver.EndpointResolutionStep.RootPart)
            {
                reason = "root-identity-match";
                return TransferDecision.Keep;
            }

            bool guidsDiffer = VesselLaunchIdentity.GuidsConclusivelyDiffer(
                recordedLaunchGuid, resolvedLaunchGuid);

            if (step == RouteEndpointResolver.EndpointResolutionStep.Pid)
            {
                if (recordedPid != resolvedPid)
                {
                    // Defensive: the pid step matches on the recorded pid, so this cannot
                    // happen today. If a future step ever returns a different pid under this
                    // label, treat it the same as a positional substitute rather than
                    // silently keeping a stale binding.
                    reason = "pid-substitute";
                    return TransferDecision.Transfer;
                }
                if (guidsDiffer)
                {
                    reason = "pid-different-launch";
                    return TransferDecision.Transfer;
                }
                reason = "pid-same-launch";
                return TransferDecision.Keep;
            }

            if (step == RouteEndpointResolver.EndpointResolutionStep.SurfaceProximity)
            {
                if (recordedPid != resolvedPid)
                {
                    reason = "proximity-substitute";
                    return TransferDecision.Transfer;
                }
                if (guidsDiffer)
                {
                    reason = "proximity-different-launch";
                    return TransferDecision.Transfer;
                }
                reason = "proximity-same-vessel";
                return TransferDecision.Keep;
            }

            reason = "no-step";
            return TransferDecision.Keep;
        }

        /// <summary>
        /// Pure transport test: is this candidate one of the route's own transports? Guid
        /// first, pid fallback - a pid match counts unless a known guid on BOTH sides
        /// conclusively disagrees, which is the same rule every other identity site in Parsek
        /// uses. A candidate whose guid continues a transport's guid through the identity link
        /// rows (<see cref="VesselLaunchIdentity.GuidContinuesThroughLinkRows"/>, the rule the
        /// vessel name store installs: a Parsek spawn, a resumed
        /// spawn or an undock re-keys a ship) is that transport too, whatever its pid.
        /// <paramref name="reason"/> is <c>route-own-transport</c> on a hit and empty
        /// otherwise, so callers log one stable token.
        /// </summary>
        internal static bool IsRouteTransport(
            uint candidatePid,
            string candidateLaunchGuid,
            IReadOnlyList<VesselIdentity> transports,
            out string reason)
        {
            reason = string.Empty;
            if (candidatePid == 0u || transports == null || transports.Count == 0)
                return false;

            for (int i = 0; i < transports.Count; i++)
            {
                VesselIdentity t = transports[i];
                if (t.Pid != 0u && t.Pid == candidatePid
                    && !VesselLaunchIdentity.GuidsConclusivelyDiffer(t.LaunchGuid, candidateLaunchGuid))
                {
                    reason = "route-own-transport";
                    return true;
                }
                // A Parsek spawn of the transport's chain tip (after a rewind, the tree's end
                // spawns it again) carries a fresh pid and guid; its identity link row points
                // back at the recorded guid.
                if (VesselLaunchIdentity.GuidContinuesThroughLinkRows(candidateLaunchGuid, t.LaunchGuid))
                {
                    reason = "route-own-transport";
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// One route endpoint that a given <see cref="RouteEndpoint"/> value belongs to.
        /// <see cref="StopIndex"/> is -1 for <see cref="EndpointRole.Origin"/>.
        /// </summary>
        internal struct EndpointOwner
        {
            public Route Route;
            public EndpointRole Role;
            public int StopIndex;
        }

        /// <summary>
        /// Pure owner search: which persisted endpoint(s) carry exactly this value. The
        /// resolver is handed a COPY of the struct, so the way back to the field that must be
        /// rebound is a value match over the route list. Ambiguity is real and benign - two
        /// routes may deliver to the same depot - and every match names the same recorded
        /// vessel, so all of them are rebound to the same resolution.
        /// </summary>
        internal static List<EndpointOwner> FindOwners(
            IReadOnlyList<Route> routes, RouteEndpoint endpoint)
        {
            var owners = new List<EndpointOwner>();
            if (routes == null) return owners;

            for (int i = 0; i < routes.Count; i++)
            {
                Route route = routes[i];
                if (route == null) continue;

                if (SameEndpoint(route.Origin, endpoint))
                {
                    owners.Add(new EndpointOwner
                    {
                        Route = route,
                        Role = EndpointRole.Origin,
                        StopIndex = -1,
                    });
                }

                if (route.Stops == null) continue;
                for (int s = 0; s < route.Stops.Count; s++)
                {
                    RouteStop stop = route.Stops[s];
                    if (stop == null) continue;
                    if (!SameEndpoint(stop.Endpoint, endpoint)) continue;
                    owners.Add(new EndpointOwner
                    {
                        Route = route,
                        Role = ClassifyStopRole(stop),
                        StopIndex = s,
                    });
                }
            }

            return owners;
        }

        /// <summary>
        /// A stop endpoint serves BOTH directions: the delivery manifests write cargo INTO it
        /// and the pickup manifests take cargo OUT of it (the pickup-source gate resolves the
        /// very same <see cref="RouteStop.Endpoint"/>). The role here is a LABEL for the log
        /// and the screen message only - the rebind is identical either way - so a stop that
        /// does both is labelled by its delivery direction.
        /// </summary>
        internal static EndpointRole ClassifyStopRole(RouteStop stop)
        {
            if (stop == null) return EndpointRole.Destination;
            bool delivers = (stop.DeliveryManifest != null && stop.DeliveryManifest.Count > 0)
                || (stop.InventoryDeliveryManifest != null && stop.InventoryDeliveryManifest.Count > 0);
            if (delivers) return EndpointRole.Destination;
            bool picks = (stop.PickupManifest != null && stop.PickupManifest.Count > 0)
                || (stop.InventoryPickupManifest != null && stop.InventoryPickupManifest.Count > 0);
            return picks ? EndpointRole.Pickup : EndpointRole.Destination;
        }

        /// <summary>
        /// Value equality over every persisted <see cref="RouteEndpoint"/> field. The
        /// coordinates are compared EXACTLY on purpose: the value being matched is a copy of
        /// the same struct the route holds, never a recomputed one, so a tolerance would only
        /// widen the match onto a neighbouring stop.
        /// </summary>
        internal static bool SameEndpoint(RouteEndpoint a, RouteEndpoint b)
        {
            return a.VesselPersistentId == b.VesselPersistentId
                && a.RootPartUId == b.RootPartUId
                // The launch guid is part of the VALUE for the same reason the pid is: a
                // rebound endpoint must no longer match its pre-transfer copy, so a caller
                // re-resolving a stale struct finds no owner instead of rebinding twice.
                && string.Equals(a.LaunchGuid, b.LaunchGuid, StringComparison.Ordinal)
                && string.Equals(a.BodyName, b.BodyName, StringComparison.Ordinal)
                && a.Latitude.Equals(b.Latitude)
                && a.Longitude.Equals(b.Longitude)
                && a.Altitude.Equals(b.Altitude)
                && a.IsSurface == b.IsSurface;
        }

        /// <summary>
        /// A route endpoint's vessel identity: the craft-baked pid, the launch-unique root
        /// part flightID and the per-launch guid, each 0 / null when unknown.
        /// </summary>
        internal struct EndpointIdentity
        {
            public uint Pid;
            public uint RootPartUId;
            public string LaunchGuid;

            internal bool IsKnown => Pid != 0u || RootPartUId != 0u;
        }

        internal static EndpointIdentity IdentityOf(RouteEndpoint endpoint)
        {
            return new EndpointIdentity
            {
                Pid = endpoint.VesselPersistentId,
                RootPartUId = endpoint.RootPartUId,
                LaunchGuid = VesselLaunchIdentity.NormalizeGuid(endpoint.LaunchGuid),
            };
        }

        /// <summary>
        /// Pure: every vessel identity the route RECORDED as an endpoint (never a transport).
        /// Read from the route's own persisted endpoints (origin and stops) and from the
        /// facts its source recordings carry about the vessels they docked with: each
        /// recording's start-docked origin proof, only when it names a known endpoint (its
        /// root part is an endpoint's root, or its guid is an endpoint's guid or joined to one
        /// through the identity link rows: the depot half the transport undocked from), and
        /// each cargo window's endpoint at the dock (<c>EndpointAtDock</c>, else
        /// <c>TransferTargetVesselPid</c> + <c>EndpointRootPartUId</c>). The persisted
        /// endpoints are mutable (a proximity transfer rebinds one to a respawn with a fresh
        /// pid, root part and guid), so the guid arm keeps a start-docked proof, the only
        /// recorded depot evidence of a start-docked origin, after such a rebind.
        /// </summary>
        internal static List<EndpointIdentity> CollectRecordedEndpointIdentities(
            Route route, Func<string, Recording> recordingById,
            ICollection<string> stationFlownWindowIds = null)
        {
            var endpoints = new List<EndpointIdentity>();
            if (route == null) return endpoints;

            AddIdentity(endpoints, IdentityOf(route.Origin));
            if (route.Stops != null)
            {
                for (int s = 0; s < route.Stops.Count; s++)
                {
                    if (route.Stops[s] != null)
                        AddIdentity(endpoints, IdentityOf(route.Stops[s].Endpoint));
                }
            }

            if (route.SourceRefs == null || recordingById == null) return endpoints;

            // Pass 1: the cargo windows. A window's endpoint is the vessel on the other side of
            // the dock from the transport, except at a dock flown from the station's half.
            var proofs = new List<RouteOriginProof>();
            for (int i = 0; i < route.SourceRefs.Count; i++)
            {
                RouteSourceRef sref = route.SourceRefs[i];
                if (sref == null || string.IsNullOrEmpty(sref.RecordingId)) continue;
                Recording rec = recordingById(sref.RecordingId);
                if (rec == null) continue;
                if (rec.RouteOriginProof != null) proofs.Add(rec.RouteOriginProof);
                if (IsOwnDockTarget(rec, stationFlownWindowIds))
                {
                    AddIdentity(endpoints, new EndpointIdentity
                    {
                        Pid = rec.VesselPersistentId,
                        LaunchGuid = VesselLaunchIdentity.NormalizeGuid(rec.RecordedVesselGuid),
                    });
                }
                if (rec.RouteConnectionWindows == null) continue;
                for (int w = 0; w < rec.RouteConnectionWindows.Count; w++)
                {
                    RouteConnectionWindow window = rec.RouteConnectionWindows[w];
                    if (window == null || IsStationFlown(window, stationFlownWindowIds)) continue;
                    if (window.EndpointAtDock.HasValue)
                    {
                        AddIdentity(endpoints, IdentityOf(window.EndpointAtDock.Value));
                    }
                    else
                    {
                        AddIdentity(endpoints, new EndpointIdentity
                        {
                            Pid = window.TransferTargetVesselPid,
                            RootPartUId = window.EndpointRootPartUId,
                        });
                    }
                }
            }

            // Pass 2: the start-docked origin proofs. A proof names the vessel on the OTHER
            // side of the recording's opening dock, which is the depot when the recording is
            // the transport's and the TRANSPORT when the recording is the depot's (a relay's
            // dock-merged leg). So a proof counts as an endpoint only when it names an endpoint
            // already known: its root part flightID (launch-unique, kept across the undock) is
            // an endpoint's root, or its guid positively names an endpoint's vessel (equal, or
            // joined through a link row; a respawn's Spawn row points at the depot it
            // continues). Otherwise it could name the carrier and drop it. Repeated until no
            // proof is added, so an accepted proof's root and guid serve the next one.
            var accepted = new bool[proofs.Count];
            bool added = true;
            while (added)
            {
                added = false;
                for (int p = 0; p < proofs.Count; p++)
                {
                    if (accepted[p]) continue;
                    RouteOriginProof proof = proofs[p];
                    var identity = new EndpointIdentity
                    {
                        Pid = proof.StartDockedOriginVesselPid,
                        RootPartUId = proof.StartDockedOriginRootPartUId,
                        LaunchGuid = VesselLaunchIdentity.NormalizeGuid(proof.StartDockedOriginVesselGuid),
                    };
                    if (!identity.IsKnown) continue;
                    bool namesEndpoint =
                        (identity.RootPartUId != 0u && HasEndpointRoot(endpoints, identity.RootPartUId))
                        || HasEndpointGuidIdentity(endpoints, identity.LaunchGuid);
                    if (!namesEndpoint) continue;
                    accepted[p] = true;
                    AddIdentity(endpoints, identity);
                    added = true;
                }
            }

            return endpoints;
        }

        private static bool HasEndpointGuidIdentity(List<EndpointIdentity> list, string guid)
        {
            if (VesselLaunchIdentity.KnownGuidOrNull(guid) == null) return false;
            for (int i = 0; i < list.Count; i++)
            {
                if (VesselLaunchIdentity.GuidsPositivelySameIdentity(list[i].LaunchGuid, guid))
                    return true;
            }
            return false;
        }

        private static bool HasEndpointRoot(List<EndpointIdentity> list, uint rootPartUId)
        {
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i].RootPartUId == rootPartUId) return true;
            }
            return false;
        }

        private static void AddIdentity(List<EndpointIdentity> list, EndpointIdentity identity)
        {
            if (!identity.IsKnown) return;
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i].Pid == identity.Pid
                    && list[i].RootPartUId == identity.RootPartUId
                    && string.Equals(list[i].LaunchGuid, identity.LaunchGuid, StringComparison.Ordinal))
                    return;
            }
            list.Add(identity);
        }

        /// <summary>
        /// Pure: is this recording the dock-merged vessel that kept the DOCK TARGET's
        /// identity? One of its own cargo windows names its own pid as the vessel docked
        /// with. A transport can never do that: at the dock both vessels are live, and KSP
        /// never lets two live vessels share a pid, so the transport's window always names
        /// another pid. No guid is needed, which covers windows recorded before the endpoint
        /// carried one. A window in <paramref name="stationFlownWindowIds"/>
        /// (<see cref="RouteAnalysisEngine.CollectFlippedWindowIds"/>) names the transport as
        /// its target and proves nothing here.
        /// </summary>
        internal static bool IsOwnDockTarget(Recording rec, ICollection<string> stationFlownWindowIds = null)
        {
            if (rec == null || rec.VesselPersistentId == 0u || rec.RouteConnectionWindows == null)
                return false;
            for (int w = 0; w < rec.RouteConnectionWindows.Count; w++)
            {
                RouteConnectionWindow window = rec.RouteConnectionWindows[w];
                if (window != null && window.TransferTargetVesselPid == rec.VesselPersistentId
                    && !IsStationFlown(window, stationFlownWindowIds))
                    return true;
            }
            return false;
        }

        private static bool IsStationFlown(RouteConnectionWindow window, ICollection<string> stationFlownWindowIds)
            => stationFlownWindowIds != null && !string.IsNullOrEmpty(window.WindowId)
                && stationFlownWindowIds.Contains(window.WindowId);

        /// <summary>
        /// Pure: is this source recording an ENDPOINT's own leg rather than the transport?
        /// A route's source refs are the composition walk's kept members, and that walk keeps
        /// the depot's own continuation after the transport undocks from it, and the
        /// dock-merged child at a stop when the stop's vessel dominated the merge. Their
        /// vessel is a depot, not the carrier. The match needs POSITIVE launch evidence: the
        /// same pid with both guids known and equal, or the recording's guid and an endpoint
        /// guid joined through the identity link rows in either direction (an undock re-keys
        /// the depot half, pointing from the leg to the endpoint; a respawn the endpoint was
        /// rebound to points from the endpoint back to the leg). Two guids that only share an
        /// ancestor (two respawns of one leg) are not joined.
        /// A recording that is its own window's dock target (<see cref="IsOwnDockTarget"/>) is
        /// an endpoint leg with no guid needed, and its identity becomes endpoint evidence for
        /// the other legs. Otherwise an unknown guid on either side keeps the recording a
        /// transport, the behaviour every route had before this rule, so the carrier is never
        /// dropped on missing evidence.
        /// </summary>
        internal static bool IsEndpointLeg(
            Recording rec, IReadOnlyList<EndpointIdentity> endpoints, out string reason,
            ICollection<string> stationFlownWindowIds = null)
        {
            reason = string.Empty;
            if (rec == null) return false;
            if (IsOwnDockTarget(rec, stationFlownWindowIds))
            {
                reason = "endpoint-dock-target";
                return true;
            }
            if (endpoints == null || endpoints.Count == 0) return false;
            string recGuid = VesselLaunchIdentity.NormalizeGuid(rec.RecordedVesselGuid);
            if (string.IsNullOrEmpty(recGuid)) return false;

            for (int i = 0; i < endpoints.Count; i++)
            {
                EndpointIdentity ep = endpoints[i];
                if (string.IsNullOrEmpty(ep.LaunchGuid)) continue;
                if (ep.Pid != 0u && ep.Pid == rec.VesselPersistentId
                    && string.Equals(ep.LaunchGuid, recGuid, StringComparison.OrdinalIgnoreCase))
                {
                    reason = "endpoint-identity";
                    return true;
                }
                // Either direction: an undock row points from the depot leg to the endpoint
                // at the dock, while a respawn's Spawn row points from the endpoint a
                // proximity transfer rebound (the respawn) back to the depot leg.
                if (VesselLaunchIdentity.GuidContinuesThroughLinkRows(recGuid, ep.LaunchGuid)
                    || VesselLaunchIdentity.GuidContinuesThroughLinkRows(ep.LaunchGuid, recGuid))
                {
                    reason = "endpoint-link";
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Pure transport collection: the vessel identity of each of the route's source
        /// recordings, EXCEPT a recording whose vessel is one of the route's endpoints
        /// (<see cref="IsEndpointLeg"/>; todo ROUTE-ENDPOINT-DEPOT-LEG-COUNTED-AS-TRANSPORT).
        /// <paramref name="recordingById"/> is the ERS lookup on the live side and a
        /// dictionary in tests. Deduped by pid; a recording with no pid contributes nothing
        /// (there is no identity to exclude on). <paramref name="endpointLegsSkipped"/> counts
        /// the endpoint legs left out.
        /// </summary>
        internal static List<VesselIdentity> CollectTransportIdentities(
            Route route, Func<string, Recording> recordingById, out int endpointLegsSkipped,
            ICollection<string> stationFlownWindowIds = null)
        {
            endpointLegsSkipped = 0;
            var transports = new List<VesselIdentity>();
            if (route == null || route.SourceRefs == null || recordingById == null)
                return transports;

            List<EndpointIdentity> endpoints =
                CollectRecordedEndpointIdentities(route, recordingById, stationFlownWindowIds);

            for (int i = 0; i < route.SourceRefs.Count; i++)
            {
                RouteSourceRef sref = route.SourceRefs[i];
                if (sref == null || string.IsNullOrEmpty(sref.RecordingId)) continue;
                Recording rec = recordingById(sref.RecordingId);
                if (rec == null || rec.VesselPersistentId == 0u) continue;
                if (IsEndpointLeg(rec, endpoints, out _, stationFlownWindowIds))
                {
                    endpointLegsSkipped++;
                    continue;
                }

                bool known = false;
                for (int t = 0; t < transports.Count; t++)
                {
                    if (transports[t].Pid != rec.VesselPersistentId) continue;
                    known = true;
                    break;
                }
                if (known) continue;

                transports.Add(new VesselIdentity
                {
                    Pid = rec.VesselPersistentId,
                    LaunchGuid = rec.RecordedVesselGuid,
                });
            }

            return transports;
        }

        /// <summary>
        /// Pure: the identities of every OTHER endpoint of the routes that own the endpoint
        /// being resolved (their origin and stops, as persisted now), for the one-vessel guard
        /// (todo ROUTE-ENDPOINT-PROXIMITY-REBINDS-BOTH-ENDS-TO-ONE-VESSEL): a proximity
        /// substitute must never be a vessel another endpoint of the same route is bound to,
        /// or the route would load from and deliver into one craft. Skipped: the owners
        /// themselves (they are being resolved), an endpoint with no identity (a KSC or
        /// harvest origin), and an endpoint that names the SAME recorded vessel as the one
        /// being resolved (a route that visits one vessel twice was recorded that way).
        /// </summary>
        internal static List<EndpointIdentity> CollectOtherEndpointIdentities(
            IReadOnlyList<EndpointOwner> owners, RouteEndpoint resolving)
        {
            var others = new List<EndpointIdentity>();
            if (owners == null) return others;
            EndpointIdentity self = IdentityOf(resolving);

            var seenRoutes = new HashSet<Route>();
            for (int i = 0; i < owners.Count; i++)
            {
                Route route = owners[i].Route;
                if (route == null || !seenRoutes.Add(route)) continue;

                if (!route.IsKscOrigin && !route.IsHarvestOrigin)
                    AddOtherEndpoint(others, route.Origin, resolving, self);
                if (route.Stops == null) continue;
                for (int s = 0; s < route.Stops.Count; s++)
                {
                    if (route.Stops[s] != null)
                        AddOtherEndpoint(others, route.Stops[s].Endpoint, resolving, self);
                }
            }
            return others;
        }

        private static void AddOtherEndpoint(
            List<EndpointIdentity> others, RouteEndpoint candidate,
            RouteEndpoint resolving, EndpointIdentity self)
        {
            if (SameEndpoint(candidate, resolving)) return;
            EndpointIdentity id = IdentityOf(candidate);
            if (!id.IsKnown) return;
            if (IdentitiesNameOneVessel(id, self)) return;
            AddIdentity(others, id);
        }

        /// <summary>
        /// Pure: do two endpoint identities name one vessel? A shared non-zero root part
        /// flightID (launch-unique) says yes, and so do launch guids that are equal or joined by
        /// a link row (an end keeps the identity its flight recorded while its ship is back
        /// under the one its end spawn gave it); otherwise the same non-zero pid with launch
        /// guids that do not conclusively differ (the <see cref="VesselLaunchIdentity"/> rule).
        /// </summary>
        internal static bool IdentitiesNameOneVessel(EndpointIdentity a, EndpointIdentity b)
        {
            if (a.RootPartUId != 0u && a.RootPartUId == b.RootPartUId) return true;
            if (VesselLaunchIdentity.GuidsPositivelySameIdentity(a.LaunchGuid, b.LaunchGuid)) return true;
            return a.Pid != 0u && a.Pid == b.Pid
                && !VesselLaunchIdentity.GuidsConclusivelyDiffer(a.LaunchGuid, b.LaunchGuid);
        }

        /// <summary>
        /// Pure: is this proximity candidate a vessel another endpoint of the same route is
        /// bound to? <paramref name="reason"/> is <c>route-other-endpoint</c> on a hit.
        /// </summary>
        internal static bool IsOtherRouteEndpoint(
            uint candidatePid, string candidateLaunchGuid, uint candidateRootPartUId,
            IReadOnlyList<EndpointIdentity> otherEndpoints, out string reason)
        {
            reason = string.Empty;
            if (otherEndpoints == null || otherEndpoints.Count == 0) return false;
            var candidate = new EndpointIdentity
            {
                Pid = candidatePid,
                RootPartUId = candidateRootPartUId,
                LaunchGuid = VesselLaunchIdentity.NormalizeGuid(candidateLaunchGuid),
            };
            if (!candidate.IsKnown) return false;
            for (int i = 0; i < otherEndpoints.Count; i++)
            {
                if (!IdentitiesNameOneVessel(otherEndpoints[i], candidate)) continue;
                reason = "route-other-endpoint";
                return true;
            }
            return false;
        }

        /// <summary>
        /// The transfer log line, built purely so a test can pin the exact grep-stable text
        /// the harness lanes read. Every number is InvariantCulture; the distance is F2 metres
        /// and reads <c>-</c> when the step that resolved carries no distance (the pid arm).
        /// </summary>
        internal static string FormatTransferLine(
            string routeId,
            EndpointRole role,
            int stopIndex,
            uint oldPid,
            string oldName,
            uint newPid,
            string newName,
            RouteEndpointResolver.EndpointResolutionStep step,
            double distanceMeters,
            bool distanceKnown,
            string bodyName,
            double ut,
            string oldLaunchGuid = null,
            string newLaunchGuid = null)
        {
            // The launch guids close the line: a craft-baked pid is reused by every launch of
            // one .craft, so a same-pid transfer would otherwise read `from=X to=X`.
            return "Route endpoint transferred: route=" + ShortId(routeId)
                + " stop=" + stopIndex.ToString(IC)
                + " role=" + RoleToken(role)
                + " from=" + oldPid.ToString(IC) + "/'" + NameOrUnknown(oldName) + "'"
                + " to=" + newPid.ToString(IC) + "/'" + NameOrUnknown(newName) + "'"
                + " step=" + StepToken(step)
                + " distance=" + (distanceKnown ? distanceMeters.ToString("F2", IC) : "-")
                + " body=" + (string.IsNullOrEmpty(bodyName) ? "<none>" : bodyName)
                + " at ut=" + ut.ToString("R", IC)
                + " fromGuid=" + GuidTokenOrUnknown(oldLaunchGuid)
                + " toGuid=" + GuidTokenOrUnknown(newLaunchGuid);
        }

        private static string GuidTokenOrUnknown(string guid)
        {
            string normalized = VesselLaunchIdentity.NormalizeGuid(guid);
            return string.IsNullOrEmpty(normalized) ? "<unknown>" : normalized;
        }

        /// <summary>
        /// The one-shot player message for a transfer. It qualifies under the no-new-surfaces
        /// rule because it announces an EVENT that changed persisted state, and it cannot
        /// repeat: the stop is rebound, so the next cycle resolves at the identity steps and
        /// never reaches this branch again.
        /// </summary>
        internal static string FormatTransferScreenMessage(
            string routeName, EndpointRole role, string oldName, string newName)
        {
            string route = string.IsNullOrEmpty(routeName) ? "Supply route" : "Supply route " + routeName;
            string verb = role == EndpointRole.Destination ? "now delivering to " : "now loading from ";
            string lost = string.IsNullOrEmpty(oldName)
                ? (role == EndpointRole.Destination ? "destination not found, " : "source not found, ")
                : oldName + " not found, ";
            return route + ": " + lost + verb + NameOrUnknown(newName);
        }

        internal static string RoleToken(EndpointRole role)
        {
            if (role == EndpointRole.Origin) return "origin";
            if (role == EndpointRole.Pickup) return "pickup";
            return "destination";
        }

        internal static string StepToken(RouteEndpointResolver.EndpointResolutionStep step)
        {
            if (step == RouteEndpointResolver.EndpointResolutionStep.SurfaceProximity) return "proximity";
            if (step == RouteEndpointResolver.EndpointResolutionStep.Pid) return "pid";
            if (step == RouteEndpointResolver.EndpointResolutionStep.RootPart) return "root-part";
            return "none";
        }

        private static string NameOrUnknown(string name)
            => string.IsNullOrEmpty(name) ? "<unknown>" : name;

        internal static string ShortId(string id)
        {
            if (string.IsNullOrEmpty(id)) return "<none>";
            return id.Length <= 8 ? id : id.Substring(0, 8);
        }

        // -----------------------------------------------------------------
        // Live side. Everything below touches KSP / the stores; the decisions
        // above stay reachable headlessly.
        // -----------------------------------------------------------------

        /// <summary>
        /// The committed routes that carry this endpoint value. Dormant routes are
        /// deliberately NOT scanned: they are the rewind subsystem's held copies, are never
        /// resolved at runtime, and rebinding one would edit state a re-fly is expected to
        /// restore verbatim.
        /// </summary>
        internal static List<EndpointOwner> FindOwnersLive(RouteEndpoint endpoint)
        {
            try
            {
                return FindOwners(RouteStore.CommittedRoutes, endpoint);
            }
            catch (Exception ex)
            {
                ParsekLog.Verbose(Tag,
                    "Endpoint owner lookup threw " + ex.GetType().Name + ": " + ex.Message
                    + "; treating endpoint as unowned");
                return new List<EndpointOwner>();
            }
        }

        /// <summary>
        /// The union of every owning route's transports, resolved through the ERS (never a raw
        /// committed-recordings read, so the ERS/ELS grep gate stays green). Only reached on
        /// the proximity step, which is itself the rare path.
        /// </summary>
        internal static List<VesselIdentity> CollectTransportIdentitiesLive(
            IReadOnlyList<EndpointOwner> owners)
        {
            var transports = new List<VesselIdentity>();
            if (owners == null || owners.Count == 0) return transports;

            Dictionary<string, Recording> byId = ErsById();
            if (byId == null || byId.Count == 0) return transports;

            Func<string, Recording> lookup = id =>
            {
                Recording found;
                return byId.TryGetValue(id, out found) ? found : null;
            };

            for (int i = 0; i < owners.Count; i++)
            {
                List<VesselIdentity> routeTransports =
                    CollectTransportIdentities(owners[i].Route, lookup, out int endpointLegs,
                        RouteAnalysisEngine.CollectFlippedWindowIds(
                            RouteTreeGuard.FindCommittedTree(owners[i].Route?.BackingMissionTreeId)));
                if (endpointLegs > 0 && owners[i].Route != null)
                {
                    // Polled with the proximity step (every second a lost endpoint is drawn),
                    // so rate limited on the route and the counts.
                    ParsekLog.VerboseRateLimited("Logistics",
                        "route-transport-set-" + owners[i].Route.Id + "-"
                        + routeTransports.Count.ToString(IC) + "-" + endpointLegs.ToString(IC),
                        "Route transport set: route=" + ShortId(owners[i].Route.Id)
                        + " transports=" + routeTransports.Count.ToString(IC)
                        + " endpointLegsSkipped=" + endpointLegs.ToString(IC)
                        + " - source recordings whose vessel is one of the route's endpoints"
                        + " are not its transport");
                }
                for (int t = 0; t < routeTransports.Count; t++)
                {
                    bool known = false;
                    for (int k = 0; k < transports.Count; k++)
                    {
                        if (transports[k].Pid != routeTransports[t].Pid) continue;
                        known = true;
                        break;
                    }
                    if (!known) transports.Add(routeTransports[t]);
                }
            }

            return transports;
        }

        // The ERS by id, memoized on the ERS list INSTANCE. EffectiveState.ComputeERS is
        // itself cached and hands back the same list until a state version moves, so
        // reference equality is an exact invalidation: a route whose endpoint is permanently
        // lost re-reaches the proximity step every frame the Logistics window draws it, and
        // rebuilding this dictionary each time would be a per-frame allocation for nothing.
        // Single-threaded by construction (the background-thread grep gate keeps it so).
        private static IReadOnlyList<Recording> cachedErs;
        private static Dictionary<string, Recording> cachedErsById;

        private static Dictionary<string, Recording> ErsById()
        {
            IReadOnlyList<Recording> ers = RouteOrchestrator.SafeComputeErs();
            if (ers == null || ers.Count == 0)
            {
                cachedErs = null;
                cachedErsById = null;
                return null;
            }
            if (ReferenceEquals(ers, cachedErs) && cachedErsById != null)
                return cachedErsById;

            var byId = new Dictionary<string, Recording>(StringComparer.Ordinal);
            for (int i = 0; i < ers.Count; i++)
            {
                Recording rec = ers[i];
                if (rec == null || string.IsNullOrEmpty(rec.RecordingId)) continue;
                byId[rec.RecordingId] = rec;
            }
            cachedErs = ers;
            cachedErsById = byId;
            return byId;
        }

        /// <summary>
        /// Apply the ruling: rebind every owning endpoint that <see cref="Evaluate"/> says
        /// must transfer, log one grep-stable Info line per rebind, and post ONE screen
        /// message per rebind. Returns the number of endpoints rebound.
        /// <paramref name="ownShipBack"/>: the vessel is the endpoint's own ship, put back by Parsek
        /// under a new identity. For the player nothing changed, so there is no message.
        /// </summary>
        internal static int ApplyTransfers(
            IReadOnlyList<EndpointOwner> owners,
            RouteEndpoint recorded,
            uint resolvedPid,
            string resolvedLaunchGuid,
            string resolvedName,
            uint resolvedRootPartFlightId,
            RouteEndpointResolver.EndpointResolutionStep step,
            double distanceMeters,
            bool distanceKnown,
            double ut,
            bool ownShipBack = false)
        {
            if (owners == null || owners.Count == 0) return 0;

            string decisionReason;
            // The endpoint's OWN recorded launch guid, not a hardcoded null: since 2026-09-06
            // a stamped endpoint persists the guid its bind read
            // (RESOLVER-PID-STEP-NOT-GUID-GATED), so Evaluate's guid arms are reachable from
            // production instead of being decided-but-dark. Null on an endpoint that never
            // carried one, which is the unknown reading and keeps those arms inert.
            if (Evaluate(recorded.VesselPersistentId, recorded.LaunchGuid,
                    resolvedPid, resolvedLaunchGuid,
                    step, out decisionReason) != TransferDecision.Transfer)
            {
                ParsekLog.Verbose(Tag,
                    "Endpoint transfer skipped: recordedPid="
                    + recorded.VesselPersistentId.ToString(IC)
                    + " resolvedPid=" + resolvedPid.ToString(IC)
                    + " step=" + StepToken(step)
                    + " reason=" + decisionReason);
                return 0;
            }

            // Headless guard: the name probe is the only FlightGlobals read on this path and
            // mono runs the failing FlightGlobals initializer at JIT of the CALLING method, so
            // the probe is a NoInlining core AND its call site carries its own catch. Without
            // both, an xUnit cell that drives a transfer dies on the static initializer
            // instead of asserting the rebind.
            string oldName = null;
            try
            {
                oldName = TryResolveLiveVesselName(recorded.VesselPersistentId);
            }
            catch
            {
                // No live name available (headless, or a scene mid-teardown): the line reads
                // '<unknown>', which is the normal case anyway - a transferred-from vessel is
                // usually gone.
            }
            int rebound = 0;

            for (int i = 0; i < owners.Count; i++)
            {
                EndpointOwner owner = owners[i];
                if (owner.Route == null) continue;

                RouteEndpoint rebind = recorded;
                rebind.VesselPersistentId = resolvedPid;
                // The resolved vessel's root part flightID is launch-unique where the pid is
                // craft-baked, so stamping it makes the NEXT resolution win at the root-part
                // step instead of walking to proximity again. Zero (unknown) clears the stale
                // recorded root rather than leaving one that names the vanished vessel.
                rebind.RootPartUId = resolvedRootPartFlightId;
                // And the resolved vessel's LAUNCH GUID, for the mirror reason: the pid being
                // written here is craft-baked, so without the guid beside it the next
                // resolution's pid step would be ungated again on a freshly rebound endpoint.
                // Null (unreadable) clears the stale recorded guid rather than leaving one
                // that names the vessel that went away - a guid from the OLD vessel against
                // the NEW pid would make every future pid match read different-launch.
                rebind.LaunchGuid = VesselLaunchIdentity.NormalizeGuid(resolvedLaunchGuid);

                if (owner.Role == EndpointRole.Origin)
                {
                    owner.Route.Origin = rebind;
                }
                else
                {
                    if (owner.Route.Stops == null
                        || owner.StopIndex < 0
                        || owner.StopIndex >= owner.Route.Stops.Count
                        || owner.Route.Stops[owner.StopIndex] == null)
                    {
                        continue;
                    }
                    owner.Route.Stops[owner.StopIndex].Endpoint = rebind;
                }

                rebound++;
                // The end is found again, so a loss a run recorded for it is over: a running
                // route must not keep reading as broken until its next run.
                if (owner.Route.Status != RouteStatus.EndpointLost
                    && RouteLostEnd.IsLoss(owner.Route.LastHoldKind, owner.Route.LastHoldDetail)
                    && RouteLostEnd.NamesEnd(owner.Route.LastHoldDetail,
                        owner.Role == EndpointRole.Origin, owner.StopIndex))
                    owner.Route.ClearHold("endpoint-transferred");
                ParsekLog.Info(Tag, FormatTransferLine(
                    owner.Route.Id, owner.Role, owner.StopIndex,
                    recorded.VesselPersistentId, oldName,
                    resolvedPid, resolvedName,
                    step, distanceMeters, distanceKnown,
                    recorded.BodyName, ut,
                    recorded.LaunchGuid, resolvedLaunchGuid)
                    + (ownShipBack ? " ownShipBack=1" : ""));
                if (ownShipBack) continue;
                ParsekLog.ScreenMessage(
                    FormatTransferScreenMessage(owner.Route.Name, owner.Role, oldName, resolvedName),
                    6f);
            }

            return rebound;
        }

        /// <summary>
        /// Best-effort live name for the pid the endpoint RECORDED. Normally null - the whole
        /// point of a transfer is that this vessel is gone - but a different-launch pid match
        /// still has one.
        /// </summary>
        [System.Runtime.CompilerServices.MethodImpl(
            System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static string TryResolveLiveVesselName(uint pid)
        {
            if (pid == 0u) return null;
            try
            {
                Vessel found;
                if (FlightGlobals.fetch != null && FlightGlobals.FindVessel(pid, out found) && found != null)
                    return found.vesselName;
            }
            catch
            {
                // Defensive, same rationale as the resolver's own probes: a stock-side null
                // during scene teardown surfaces as an unknown name, never a crash.
            }
            return null;
        }

        /// <summary>
        /// The live vessel's launch guid in the shape <see cref="VesselLaunchIdentity"/>
        /// normalizes, or null when it cannot be read.
        /// </summary>
        internal static string TryReadLaunchGuid(Vessel v)
        {
            if (v == null) return null;
            try
            {
                return v.id == Guid.Empty ? null : v.id.ToString("N", IC);
            }
            catch
            {
                return null;
            }
        }
    }
}
