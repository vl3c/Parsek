using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek.Logistics
{
    /// <summary>
    /// Resolves a saved <see cref="RouteEndpoint"/> to a live <c>Vessel</c>.
    /// First tries the O(1) persistent-id lookup; if that misses and the
    /// endpoint is surface-typed, falls back to a great-circle proximity
    /// search bounded by <see cref="RouteOrchestrator.SurfaceProximityRadiusMeters"/>.
    /// Ghost map vessels are always excluded.
    ///
    /// The proximity search is split off into a pure helper
    /// (<see cref="TrySurfaceFallbackPure"/>) that takes a flat list of
    /// <see cref="SurfaceVesselSnapshot"/> records so xUnit can exercise the
    /// branch without constructing live <c>Vessel</c> instances.
    ///
    /// <para>THE PROXIMITY STEP IS A TRANSFER, NOT A SUBSTITUTION (operator ruling
    /// 2026-09-04). When it lands on a vessel other than the recorded one, the persisted
    /// endpoint is REBOUND to it by <see cref="RouteEndpointTransfer"/> - so the next cycle
    /// resolves it by identity, the save names the new vessel, and the player is told once -
    /// and the owning route's own TRANSPORT is excluded from the candidate set, because a
    /// route's carrier parked back at the dock is routinely the nearest surface vessel to the
    /// recorded coordinates. Both need to know which route owns the endpoint, which is why
    /// that lookup happens on this step and nowhere earlier.</para>
    ///
    /// <para>BEFORE ANY "NOT FOUND" (a miss of the identity steps) two questions are asked,
    /// <see cref="FindReturnedShip"/> and <see cref="RouteEndpointChainHold"/>: is the ship back
    /// under a new identity, and is it held back for a saved flight. A held ship is not lost, so
    /// the proximity step does not run and no neighbour takes the route over.</para>
    /// </summary>
    internal static class RouteEndpointResolver
    {
        /// <summary>The "not found" reason of an end with no surface to search (one in orbit), where
        /// no nearby vessel can take its place. Hold presentation keys on it.</summary>
        internal const string NoSurfaceFallbackReason = "pid-miss-no-surface-fallback";

        /// <summary>
        /// Minimal POCO surface used by <see cref="TrySurfaceFallbackPure"/>.
        /// Production callers convert the live <c>Vessel</c> list to this shape
        /// before invoking the pure helper; tests construct records directly.
        /// </summary>
        /// <summary>
        /// One step of endpoint resolution, in the order they are attempted.
        /// <see cref="EndpointResolutionStep.None"/> means "no step left to try".
        /// </summary>
        internal enum EndpointResolutionStep
        {
            None = 0,
            RootPart = 1,
            Pid = 2,
            SurfaceProximity = 3,
        }

        /// <summary>
        /// THE STEP ORDER, and the ONLY place it exists. Pure / static: given the step just
        /// attempted and which inputs the endpoint carries, returns the next step to try.
        /// <see cref="TryResolveEndpoint"/> drives itself from this and holds no ordering of
        /// its own, so a reordering here changes production behaviour AND reds
        /// <c>RouteEndpointStepOrderTests</c> - which is the point: an order expressed as the
        /// sequence of if-blocks in the caller could be swapped with the whole suite green.
        ///
        /// <para>WHY ROOT-PART IS FIRST. A start-docked origin carries NO pid (the depot's
        /// own <c>Vessel</c> is destroyed by <c>Part.Couple</c> at the dock), so if proximity
        /// ran first the origin would resolve to whatever surface vessel is nearest the
        /// recorded coordinates - routinely the TRANSPORT parked back at the depot, i.e. a
        /// route paying itself. Identity must beat position, and a known identity must beat a
        /// pid too, because a <c>persistentId</c> is craft-baked and can name a different
        /// launch of the same craft file where a part <c>flightID</c> cannot.</para>
        /// </summary>
        internal static EndpointResolutionStep NextEndpointStep(
            EndpointResolutionStep previous,
            bool rootIdKnown,
            bool pidKnown,
            bool proximityEligible)
        {
            if (previous == EndpointResolutionStep.None && rootIdKnown)
                return EndpointResolutionStep.RootPart;
            if (previous <= EndpointResolutionStep.RootPart && pidKnown)
                return EndpointResolutionStep.Pid;
            if (previous <= EndpointResolutionStep.Pid && proximityEligible)
                return EndpointResolutionStep.SurfaceProximity;
            return EndpointResolutionStep.None;
        }

        /// <summary>
        /// Pure whole-resolution walk over <see cref="NextEndpointStep"/>: given which inputs
        /// exist and which steps WOULD match, returns the step that actually wins (or
        /// <see cref="EndpointResolutionStep.None"/>). Exists so the ORDER can be pinned
        /// headlessly against the same function production drives - no live
        /// <c>FlightGlobals</c>, no <c>Vessel</c>.
        /// </summary>
        internal static EndpointResolutionStep ResolveEndpointStepPure(
            bool rootIdKnown, bool rootMatches,
            bool pidKnown, bool pidMatches,
            bool proximityEligible, bool proximityMatches)
        {
            EndpointResolutionStep step = EndpointResolutionStep.None;
            while (true)
            {
                step = NextEndpointStep(step, rootIdKnown, pidKnown, proximityEligible);
                switch (step)
                {
                    case EndpointResolutionStep.RootPart:
                        if (rootMatches) return step;
                        break;
                    case EndpointResolutionStep.Pid:
                        if (pidMatches) return step;
                        break;
                    case EndpointResolutionStep.SurfaceProximity:
                        if (proximityMatches) return step;
                        break;
                    default:
                        return EndpointResolutionStep.None;
                }
            }
        }

        /// <summary>
        /// Minimal POCO for the ROOT-PART identity step. Deliberately unfiltered by body
        /// or situation: a root-part id names one physical vessel wherever it is, so an
        /// orbital depot resolves through this step even though it can never reach the
        /// surface fallback.
        /// </summary>
        internal struct RootIdVesselSnapshot
        {
            public uint PersistentId;
            /// <summary>Root part flightID; 0 when neither the live parts nor the proto
            /// snapshot could supply one (the vessel is then never a root match).</summary>
            public uint RootPartFlightId;
            /// <summary>
            /// EVERY part flightID this vessel carries, for the DOCKED-COMPOSITE arm.
            /// <c>Part.Couple</c> merges two craft into the DOMINANT half's <c>Vessel</c>
            /// (<c>Vessel.GetDominantVessel</c>: higher <c>VesselType</c>, then heavier, then
            /// larger guid), and the absorbed half's root part stays aboard as an ORDINARY
            /// part - re-parented, never renumbered. So a base with a dominant visitor docked
            /// to it is no vessel's ROOT any more, and matching only on
            /// <see cref="RootPartFlightId"/> would lose it for exactly as long as the pair
            /// stays docked. Null / empty in pure-test contexts that only exercise the root
            /// arm.
            /// </summary>
            public IReadOnlyList<uint> PartFlightIds;
            /// <summary>The live <c>Vessel</c> for the resolver to return; null in pure-test contexts.</summary>
            public Vessel Vessel;
        }

        internal struct SurfaceVesselSnapshot
        {
            public uint PersistentId;
            /// <summary>
            /// KSP's per-launch <c>Vessel.id</c> guid, normalized, when it can be read;
            /// null/empty means unknown. Only the transport exclusion reads it, and an unknown
            /// guid there means "no evidence", never "a different launch" (the
            /// <see cref="VesselLaunchIdentity"/> contract).
            /// </summary>
            public string LaunchGuid;
            /// <summary>
            /// The vessel's root part <c>flightID</c> (launch-unique), 0 when unknown. Read
            /// only by the one-vessel guard, which compares it with the root ids another
            /// endpoint of the same route was bound to.
            /// </summary>
            public uint RootPartFlightId;
            public string BodyName;
            public Vessel.Situations Situation;
            /// <summary>World-space position used for distance comparison.</summary>
            public Vector3d WorldPosition;
            /// <summary>The live <c>Vessel</c> reference for the resolver to return; null in pure-test contexts.</summary>
            public Vessel Vessel;
        }

        /// <summary>
        /// Production entry point. Three steps, in this order: ROOT PART ID, then PID,
        /// then surface proximity. Returns <c>false</c> with a stable reason token on
        /// failure. Logs which step resolved.
        ///
        /// <para>THE ROOT-PART STEP IS FIRST AND THAT ORDER IS THE CONTRACT. A start-docked
        /// origin carries no pid at all (the depot's <c>Vessel</c> is destroyed by
        /// <c>Part.Couple</c> at the dock), so without it the origin would fall straight
        /// through to proximity and resolve to WHATEVER surface vessel is nearest the
        /// recorded coordinates - which, for a shuttle route, is routinely the TRANSPORT
        /// parked back at the depot. That is exactly the "deducts from the origin depot,
        /// NOT the transport" case the design doc names, so the identity has to win before
        /// any positional guess is made.</para>
        ///
        /// <para>Guid-free BY CONSTRUCTION, not by omission: a part <c>flightID</c> is
        /// assigned per launch and is never written into the <c>.craft</c>, so it cannot
        /// collide across launches the way a <c>persistentId</c> does and there is nothing
        /// for a launch-guid gate to disambiguate. It also survives the split that creates
        /// the depot's own vessel: <c>Part.Undock(newVesselInfo)</c> looks the part up as
        /// <c>this.vessel[newVesselInfo.rootPartUId]</c>, calls
        /// <c>part.SetHierarchyRoot(part)</c> and builds the new <c>Vessel</c> on that
        /// part's GameObject (decompiled KSP 1.12.5), so the undocked half's
        /// <c>rootPart.flightID</c> IS the <c>rootPartUId</c> the proof recorded - while
        /// the same method assigns <c>vessel.id = Guid.NewGuid()</c>, which is why matching
        /// on a launch guid here would be actively wrong.</para>
        ///
        /// <para><paramref name="ownShipOnly"/> leaves the proximity step out: the answer is the
        /// endpoint's own ship or none, and no route is rebound.</para>
        /// </summary>
        internal static bool TryResolveEndpoint(
            RouteEndpoint endpoint,
            out Vessel vessel,
            out string reason,
            bool ownShipOnly = false)
        {
            vessel = null;
            reason = string.Empty;

            // THE ORDER IS NOT WRITTEN HERE. Every "which step next" decision comes from the
            // pure NextEndpointStep, so this method cannot be silently reordered: the blocks
            // below are dispatched BY step rather than arranged in an order of their own.
            bool rootIdKnown = endpoint.RootPartUId != 0u;
            bool pidKnown = endpoint.VesselPersistentId != 0u;
            bool proximityEligible = endpoint.IsSurface && !ownShipOnly
                && !string.IsNullOrEmpty(endpoint.BodyName)
                && FlightGlobals.Vessels != null;

            EndpointResolutionStep step = EndpointResolutionStep.None;
            while ((step = NextEndpointStep(step, rootIdKnown, pidKnown, proximityEligible))
                   != EndpointResolutionStep.None)
            {
                if (step == EndpointResolutionStep.RootPart)
                {
                    // THE PART SETS ARE BUILT LAZILY, and that is a cost decision, not a
                    // style one. This step runs EVERY FRAME the Logistics window draws a
                    // route, so collecting a part-id list per live vessel on the common path
                    // would be a per-frame allocation for a pass that almost never runs. Pass
                    // 1 (own root) uses the cheap snapshots; only a total miss - the
                    // docked-composite case and the permanently-lost case - rebuilds them
                    // with part sets.
                    //
                    // AND THE MISS IS MEMOIZED, because "it already pays for the proximity
                    // build below" is only true for a SURFACE endpoint: proximityEligible
                    // gates on IsSurface, so an ORBITAL endpoint whose depot is gone misses
                    // pass 1, walks every part of every vessel in pass 2, and then has no
                    // proximity step to reach - every frame the window is open, forever.
                    // ShouldRunDeepRootScan bounds that to one deep walk per (endpoint,
                    // live-vessel-set) per DeepRootScanNegativeCacheFrames. Correctness cost
                    // is a bounded DELAY, never a wrong answer: the memo is dropped the
                    // moment the live vessel COUNT changes, which is exactly what a dock (2
                    // -> 1) or an undock (1 -> 2) does - the transitions that make a
                    // previously-missing root newly findable.
                    List<RootIdVesselSnapshot> rootSnapshots =
                        BuildRootIdSnapshots(FlightGlobals.Vessels, includePartSets: false);
                    bool rootMatched = TryRootPartMatchPure(
                        endpoint.RootPartUId,
                        rootSnapshots,
                        GhostMapPresence.GhostOrDronePidSet(),
                        out Vessel byRoot,
                        out uint rootPickedPid,
                        out uint rootCollidingPid,
                        out string rootReason);
                    if (!rootMatched && rootReason == "no-root-match")
                    {
                        int liveVesselCount =
                            FlightGlobals.Vessels != null ? FlightGlobals.Vessels.Count : 0;
                        int nowFrame = ReadFrameCount();
                        if (ShouldRunDeepRootScan(
                                endpoint.RootPartUId, liveVesselCount, nowFrame,
                                deepRootScanMemo, DeepRootScanNegativeCacheFrames))
                        {
                            rootSnapshots = BuildRootIdSnapshots(
                                FlightGlobals.Vessels, includePartSets: true);
                            rootMatched = TryRootPartMatchPure(
                                endpoint.RootPartUId,
                                rootSnapshots,
                                GhostMapPresence.GhostOrDronePidSet(),
                                out byRoot,
                                out rootPickedPid,
                                out rootCollidingPid,
                                out rootReason);
                            deepRootScanMemo = rootMatched
                                ? default(DeepRootScanMemo)
                                : new DeepRootScanMemo
                                {
                                    RootPartUId = endpoint.RootPartUId,
                                    VesselCount = liveVesselCount,
                                    AtFrame = nowFrame,
                                };
                        }
                    }
                    if (rootMatched)
                    {
                        vessel = byRoot;
                        // AMBIGUITY IS ANNOUNCED ON THE SUCCESS PATH. Two live vessels sharing
                        // one root flightID is impossible in a healthy save, and taking the
                        // first SILENTLY would let a route debit an arbitrary one of them
                        // forever with no trace. Both ids are named, so the log identifies the
                        // pair rather than only complaining that a pair exists.
                        if (rootReason == "root-match-ambiguous"
                            || rootReason == "docked-composite-match-ambiguous")
                        {
                            ParsekLog.Warn("Logistics",
                                "Endpoint root-part match AMBIGUOUS: rootPartUId="
                                + endpoint.RootPartUId.ToString(CultureInfo.InvariantCulture)
                                + " pickedPid=" + rootPickedPid.ToString(CultureInfo.InvariantCulture)
                                + " collidingPid=" + rootCollidingPid.ToString(CultureInfo.InvariantCulture)
                                + " reason=" + rootReason
                                + " - two vessels report the same part flightID; taking the first");
                        }
                        // THE DOCKED-COMPOSITE ARM IS ANNOUNCED TOO, and at Info rather than
                        // Verbose: it is a standing condition an operator will want to see
                        // when a delivery lands somewhere unexpected - the recorded endpoint
                        // is currently INSIDE a merged craft whose pid is not the recorded
                        // one. The writers then touch only the endpoint's own parts of that
                        // composite (RouteEndpointPartScope). Rate-limited on a key
                        // that carries the resolved pid, so a re-dock to a different visitor
                        // prints at once while a stable pair prints once.
                        if (rootReason == "docked-composite-match"
                            || rootReason == "docked-composite-match-ambiguous")
                        {
                            ParsekLog.InfoRateLimited("Logistics",
                                "endpoint-docked-composite-"
                                + endpoint.RootPartUId.ToString(CultureInfo.InvariantCulture)
                                + "-" + rootPickedPid.ToString(CultureInfo.InvariantCulture),
                                "Endpoint resolved through a DOCKED COMPOSITE: rootPartUId="
                                + endpoint.RootPartUId.ToString(CultureInfo.InvariantCulture)
                                + " recordedPid="
                                + endpoint.VesselPersistentId.ToString(CultureInfo.InvariantCulture)
                                + " compositePid=" + rootPickedPid.ToString(CultureInfo.InvariantCulture)
                                + " - the recorded endpoint is docked to another craft and the"
                                + " merged vessel carries the other half's persistentId; the"
                                + " route resolves it by part identity and is NOT rebound",
                                30.0);
                        }
                        ParsekLog.VerboseRateLimited("Logistics",
                            "endpoint-resolved-root-"
                            + endpoint.RootPartUId.ToString(CultureInfo.InvariantCulture)
                            + "-" + rootPickedPid.ToString(CultureInfo.InvariantCulture)
                            + "-" + (string.IsNullOrEmpty(rootReason) ? "-" : rootReason),
                            "Endpoint resolved: step=root-part rootPartUId="
                            + endpoint.RootPartUId.ToString(CultureInfo.InvariantCulture)
                            + " pid=" + rootPickedPid.ToString(CultureInfo.InvariantCulture)
                            + " reason=" + (string.IsNullOrEmpty(rootReason) ? "-" : rootReason));
                        return true;
                    }
                    ParsekLog.VerboseRateLimited("Logistics",
                        "endpoint-root-missed-"
                        + endpoint.RootPartUId.ToString(CultureInfo.InvariantCulture)
                        + "-" + rootReason
                        + "-" + rootSnapshots.Count.ToString(CultureInfo.InvariantCulture),
                        "Endpoint root-part step missed: rootPartUId="
                        + endpoint.RootPartUId.ToString(CultureInfo.InvariantCulture)
                        + " reason=" + rootReason
                        + " candidates=" + rootSnapshots.Count.ToString(CultureInfo.InvariantCulture));
                    continue;
                }

                if (step == EndpointResolutionStep.Pid)
                {
                    // A CORROBORATING FALLBACK BEHIND THE ROOT-PART STEP, GUID-GATED SINCE
                    // 2026-09-06. It runs only when the endpoint carries no root id or that
                    // root no longer resolves. A persistentId is craft-baked and is reused
                    // verbatim on every launch of the same .craft, so a bare match can name a
                    // DIFFERENT launch - the exact trap VesselLaunchIdentity exists for, and
                    // in this step's own reachable case (the depot's root no longer resolves)
                    // the vessel it would match is precisely a same-craft sibling standing
                    // where the depot was.
                    //
                    // THE GATE IS THE STANDARD ONE, NOT A STRICTER ONE: a match is refused
                    // ONLY when both guids are known and conclusively differ. An endpoint with
                    // no persisted guid (every route built before the key existed, every KSC
                    // origin, every evidence-free pid stamp) or a live vessel whose guid
                    // cannot be read degrades to the ungated match it always had, which is
                    // CLAUDE.md's unknown-guid rule. A refusal is not a dead end either: the
                    // walk falls through to the surface-proximity step, which resolves
                    // positionally and then REBINDS through RouteEndpointTransfer, so the
                    // route follows the depot actually standing there instead of paying a
                    // stranger by name.
                    // THE WHOLE DECISION IS PURE AND LIVES IN DecidePidStep. This block reads
                    // live state (the pid lookup, the ghost set, the vessel's guid) and then
                    // DISPATCHES; it decides nothing of its own, so the refusal arm is
                    // headlessly reachable and cannot be deleted while the suite stays green.
                    Vessel byPid = ResolveByPid(endpoint.VesselPersistentId);
                    HashSet<uint> ghostPids = GhostMapPresence.GhostOrDronePidSet();
                    bool candidateUsable = byPid != null
                        && (ghostPids == null || !ghostPids.Contains(byPid.persistentId));
                    string liveGuid = candidateUsable
                        ? RouteEndpointTransfer.TryReadLaunchGuid(byPid)
                        : null;
                    PidStepOutcome pidOutcome = DecidePidStep(
                        candidateUsable, endpoint.LaunchGuid, liveGuid);

                    if (pidOutcome == PidStepOutcome.Accept)
                    {
                        vessel = byPid;
                        ParsekLog.VerboseRateLimited("Logistics",
                            "endpoint-resolved-pid-"
                            + endpoint.VesselPersistentId.ToString(CultureInfo.InvariantCulture)
                            + "-" + ClassifyPidGuidGate(endpoint.LaunchGuid, liveGuid),
                            "Endpoint resolved: step=pid pid="
                            + endpoint.VesselPersistentId.ToString(CultureInfo.InvariantCulture)
                            + " guidGate=" + ClassifyPidGuidGate(endpoint.LaunchGuid, liveGuid));
                        return true;
                    }
                    if (pidOutcome == PidStepOutcome.RefuseDifferentLaunch)
                    {
                        ParsekLog.VerboseRateLimited("Logistics",
                            "endpoint-pid-refused-"
                            + endpoint.VesselPersistentId.ToString(CultureInfo.InvariantCulture)
                            + "-" + GuidToken(endpoint.LaunchGuid) + "-" + GuidToken(liveGuid),
                            "Endpoint pid step refused: pid="
                            + endpoint.VesselPersistentId.ToString(CultureInfo.InvariantCulture)
                            + " reason=" + PidGuidGateDifferentLaunch
                            + " recordedGuid=" + GuidToken(endpoint.LaunchGuid)
                            + " liveGuid=" + GuidToken(liveGuid)
                            + " - a craft-baked persistentId matched a DIFFERENT launch of"
                            + " the same craft; falling through to the next step");
                    }
                    continue;
                }

                // EndpointResolutionStep.SurfaceProximity - the last step, so it returns
                // either way.
                //
                // NOT WHILE THE SHIP IS HELD for a saved flight: it is out of the world until
                // that flight ends, the two identity steps above miss for exactly that span, and
                // proximity would REBIND the route to a craft parked nearby - permanently, since
                // the neighbour's root part then wins the first step once the ship is back
                // (ROUTE-ENDPOINT-CHAIN-GHOST-PROXIMITY-REBIND). A ship no saved flight brings
                // back is not held and still transfers below. And once the ship is back under a
                // new identity it is the only candidate, wherever its neighbours stand.
                Vessel returnedBase = FindReturnedShip(endpoint);
                if (returnedBase == null && IsHeldForSavedFlight(endpoint, out reason))
                    return false;

                CelestialBody body = ResolveBodyByName(endpoint.BodyName);
                if (body == null)
                {
                    reason = "body-unresolved";
                    return false;
                }

                Vector3d endpointWorldPos = body.GetWorldSurfacePosition(
                    endpoint.Latitude, endpoint.Longitude, endpoint.Altitude);

                List<SurfaceVesselSnapshot> snapshots = BuildSurfaceSnapshots(
                    returnedBase != null ? new List<Vessel> { returnedBase } : FlightGlobals.Vessels,
                    endpoint.BodyName);

                // THE ROUTE CONTEXT, resolved only on this step. Two things need it and
                // nothing earlier does: the TRANSPORT EXCLUSION (a route must never pay or
                // load from its own carrier, measured as the runner-up at 16.42 m by RVR-18),
                // and the REBIND that turns a positional substitution into a persisted
                // transfer. The resolver is handed a copy of the endpoint struct, so the way
                // back to the persisted field is a value match over the committed routes.
                List<RouteEndpointTransfer.EndpointOwner> owners =
                    RouteEndpointTransfer.FindOwnersLive(endpoint);
                List<RouteEndpointTransfer.VesselIdentity> transports =
                    RouteEndpointTransfer.CollectTransportIdentitiesLive(owners);
                // THE ONE-VESSEL GUARD (ROUTE-ENDPOINT-PROXIMITY-REBINDS-BOTH-ENDS-TO-ONE-
                // VESSEL): a vessel another endpoint of the same route is bound to is never a
                // substitute, or the route would load from and deliver into one craft.
                List<RouteEndpointTransfer.EndpointIdentity> otherEndpoints =
                    RouteEndpointTransfer.CollectOtherEndpointIdentities(owners, endpoint);

                bool resolved = TrySurfaceFallbackPure(
                    endpointWorldPos,
                    endpoint.BodyName,
                    snapshots,
                    GhostMapPresence.GhostOrDronePidSet(),
                    transports,
                    otherEndpoints,
                    RouteOrchestrator.SurfaceProximityRadiusMeters,
                    out vessel,
                    out uint proximityPid,
                    out double proximityDistance,
                    out int transportsSkipped,
                    out int otherEndpointsSkipped,
                    out uint otherEndpointSkippedPid,
                    out reason);
                // The proximity step runs every second the Logistics window draws a lost
                // endpoint, so its lines are rate limited; the endpoint and the outcome are
                // in the key, so a CHANGED outcome prints at once.
                string proximityKey = EndpointLogKey(endpoint);
                if (transportsSkipped > 0)
                {
                    ParsekLog.VerboseRateLimited("Logistics",
                        "endpoint-proximity-transport-" + proximityKey + "-"
                        + transportsSkipped.ToString(CultureInfo.InvariantCulture),
                        "Endpoint proximity transport excluded: skipped="
                        + transportsSkipped.ToString(CultureInfo.InvariantCulture)
                        + " reason=route-own-transport"
                        + " body=" + endpoint.BodyName);
                }
                if (otherEndpointsSkipped > 0)
                {
                    ParsekLog.InfoRateLimited("Logistics",
                        "endpoint-proximity-other-endpoint-" + proximityKey + "-"
                        + otherEndpointSkippedPid.ToString(CultureInfo.InvariantCulture),
                        FormatOtherEndpointRefusal(endpoint, otherEndpointsSkipped,
                            otherEndpointSkippedPid, resolved, proximityPid),
                        30.0);
                }
                ParsekLog.VerboseRateLimited("Logistics",
                    "endpoint-proximity-step-" + proximityKey + "-" + (resolved ? "1" : "0")
                    + "-" + proximityPid.ToString(CultureInfo.InvariantCulture)
                    + "-" + (string.IsNullOrEmpty(reason) ? "-" : reason),
                    "Endpoint proximity step: resolved=" + (resolved ? "1" : "0")
                    + " pid=" + proximityPid.ToString(CultureInfo.InvariantCulture)
                    + " reason=" + (string.IsNullOrEmpty(reason) ? "-" : reason)
                    + " body=" + endpoint.BodyName);
                if (resolved)
                {
                    RouteEndpointTransfer.ApplyTransfers(
                        owners,
                        endpoint,
                        proximityPid,
                        RouteEndpointTransfer.TryReadLaunchGuid(vessel),
                        vessel != null ? vessel.vesselName : null,
                        ResolveRootPartFlightId(vessel),
                        EndpointResolutionStep.SurfaceProximity,
                        proximityDistance,
                        true,
                        ReadUniversalTime(),
                        ownShipBack: returnedBase != null);
                }
                else if (returnedBase != null)
                {
                    // Back, but standing elsewhere: still the ship, like one that drove away.
                    vessel = returnedBase;
                    reason = string.Empty;
                    return true;
                }
                return resolved;
            }

            // An end with no surface to search (an orbital station, or its own ship only): the same two questions
            // before it reads as lost.
            vessel = FindReturnedShip(endpoint);
            if (vessel != null)
                return true;
            if (IsHeldForSavedFlight(endpoint, out reason))
                return false;
            reason = NoSurfaceFallbackReason;
            return false;
        }

        // The identities FindReturnedShip looks for, kept across calls so each logs the ship it
        // found once per change and reads the link rows once per link-row version.
        private static readonly LiveStationIdentityCache returnedShips =
            new LiveStationIdentityCache("Logistics", "route-endpoint");

        /// <summary>
        /// The live vessel that IS the endpoint's ship under another identity, or null. The end of
        /// a saved flight spawns its ship with a new guid, pid and part flightIDs
        /// (<c>VesselSpawner.RegenerateVesselIdentity</c>), and only the identity link row it writes
        /// names the ship it continues, so the root-part and pid steps cannot find it. This
        /// lookup rebinds nothing: an orbital end, and a surface end whose ship stands away from
        /// its recorded spot, keep the recorded identity, which finds the ship again after another
        /// rewind too (two spawns of one ship are not linked to each other). A surface end whose
        /// ship stands at its spot is then rebound to it by the proximity step. A vessel another
        /// endpoint of the same route is bound to is never the answer.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Vessel FindReturnedShip(RouteEndpoint endpoint)
        {
            if (VesselLaunchIdentity.KnownGuidOrNull(endpoint.LaunchGuid) == null) return null;
            Vessel v = LiveStationVessels.Find(
                returnedShips.For(endpoint.VesselPersistentId, endpoint.LaunchGuid), out _, out _);
            if (v == null) return null;
            bool otherEnd = RouteEndpointTransfer.IsOtherRouteEndpoint(
                v.persistentId, RouteEndpointTransfer.TryReadLaunchGuid(v), ResolveRootPartFlightId(v),
                RouteEndpointTransfer.CollectOtherEndpointIdentities(
                    RouteEndpointTransfer.FindOwnersLive(endpoint), endpoint), out _);
            ParsekLog.VerboseRateLimited("Logistics",
                "endpoint-returned-ship-" + EndpointLogKey(endpoint) + "-"
                + v.persistentId.ToString(CultureInfo.InvariantCulture) + (otherEnd ? "-other" : ""),
                "Endpoint ship is back under a new identity: recordedPid="
                + endpoint.VesselPersistentId.ToString(CultureInfo.InvariantCulture)
                + " livePid=" + v.persistentId.ToString(CultureInfo.InvariantCulture)
                + " vessel='" + (v.vesselName ?? "<none>") + "'"
                + (otherEnd ? " - refused, another endpoint of the route is bound to it" : ""));
            return otherEnd ? null : v;
        }

        private static bool IsHeldForSavedFlight(RouteEndpoint endpoint, out string reason)
        {
            reason = string.Empty;
            double nowUT = ReadUniversalTime();
            if (!RouteEndpointChainHold.IsEndpointHeldLive(endpoint, nowUT, out SavedFlightHold.Answer hold))
                return false;
            RouteEndpointChainHold.LogHold(endpoint, hold, nowUT);
            reason = RouteEndpointChainHold.FormatReason(hold.UntilUT);
            return true;
        }

        /// <summary>
        /// The last DEEP root-part scan (the part-set pass) that found nothing, so the same
        /// fruitless walk is not repeated on every OnGUI frame. Live state, single-threaded,
        /// and a pure MISS memo: a hit clears it, and it is consulted only after pass 1 has
        /// already missed - so it can delay a resolution by at most
        /// <see cref="DeepRootScanNegativeCacheFrames"/> frames and can never produce one.
        /// </summary>
        internal struct DeepRootScanMemo
        {
            /// <summary>The endpoint root id the miss was recorded for; 0 = nothing memoized.</summary>
            public uint RootPartUId;
            /// <summary><c>FlightGlobals.Vessels.Count</c> when the miss was recorded.</summary>
            public int VesselCount;
            /// <summary><c>Time.frameCount</c> when the miss was recorded. FRAMES, not UT:
            /// a UT budget evaporates under time warp, which is exactly when a stale route
            /// window is left drawing.</summary>
            public int AtFrame;
        }

        /// <summary>How long a deep-scan miss is trusted, in frames (about two seconds at
        /// 60 fps). Small enough that a change the vessel COUNT does not witness - a part
        /// renumbered under an unchanged roster - still self-heals promptly.</summary>
        internal const int DeepRootScanNegativeCacheFrames = 120;

        private static DeepRootScanMemo deepRootScanMemo;

        /// <summary>
        /// Pure: should the expensive part-set scan run, given the last recorded miss? Any
        /// of - a DIFFERENT endpoint, a CHANGED live-vessel count (a dock or an undock, the
        /// transitions that make a missing root findable), a non-advancing frame counter
        /// (a scene reload or a bogus reading, never trusted), or an expired budget - runs
        /// it. Written as a should-RUN rather than a should-SKIP so the fail-open direction
        /// is the default one.
        /// </summary>
        internal static bool ShouldRunDeepRootScan(
            uint rootPartUId, int liveVesselCount, int nowFrame,
            DeepRootScanMemo memo, int cacheFrames)
        {
            if (memo.RootPartUId == 0u || memo.RootPartUId != rootPartUId) return true;
            if (memo.VesselCount != liveVesselCount) return true;
            // <= 0 is the UNKNOWN-CLOCK reading (ReadFrameCount's catch, or the very first
            // frame): no budget can be measured against it, so run.
            if (nowFrame <= 0 || memo.AtFrame <= 0) return true;
            int elapsed = nowFrame - memo.AtFrame;
            if (elapsed < 0) return true;
            return elapsed >= cacheFrames;
        }

        /// <summary>Test seam: drops the deep-scan miss memo.</summary>
        internal static void ResetForTesting()
        {
            deepRootScanMemo = default(DeepRootScanMemo);
        }

        /// <summary>Frame counter for the miss memo, defensive for the same reason the other
        /// live probes here are: an unreadable clock must cost a rescan, not a crash.</summary>
        private static int ReadFrameCount()
        {
            try
            {
                return UnityEngine.Time.frameCount;
            }
            catch
            {
                return 0;
            }
        }

        /// <summary>The one refusing reading of <see cref="ClassifyPidGuidGate"/>, and the
        /// token the refusal log prints. A constant because
        /// <see cref="DecidePidStep"/> compares against it: the token and the decision are
        /// the same fact, so a rename cannot leave a log saying one thing and a gate doing
        /// another.</summary>
        internal const string PidGuidGateDifferentLaunch = "different-launch";

        /// <summary>What the PID step does with the candidate it found.</summary>
        internal enum PidStepOutcome
        {
            /// <summary>No usable live vessel for the recorded pid (none resolved, or the
            /// only match is a Parsek ghost). Falls through to the next step.</summary>
            NoCandidate = 0,
            /// <summary>A live vessel matched and the guid gate admits it.</summary>
            Accept = 1,
            /// <summary>A live vessel matched but its launch guid CONCLUSIVELY differs from
            /// the endpoint's: a craft-baked pid naming a different launch of the same
            /// .craft. Falls through to the next step (proximity), which resolves
            /// positionally and rebinds - never a dead end.</summary>
            RefuseDifferentLaunch = 2,
        }

        /// <summary>
        /// THE PID STEP'S WHOLE DECISION, pure. <see cref="TryResolveEndpoint"/> reads the
        /// live state and then dispatches on this, holding no branch of its own - which is
        /// what makes the refusal arm reachable headlessly. Routed THROUGH
        /// <see cref="ClassifyPidGuidGate"/> rather than re-testing
        /// <c>GuidsConclusivelyDiffer</c> beside it, so the token an operator reads in the
        /// log and the gate that refused are one function: mutate the classifier and the
        /// gate moves with it.
        /// </summary>
        /// <param name="candidateUsable">A live non-ghost vessel resolved for the
        /// endpoint's persistentId.</param>
        /// <param name="recordedGuid">The endpoint's persisted launch guid (may be
        /// null/empty - that is "no evidence", not "differs").</param>
        /// <param name="liveGuid">The candidate's launch guid, or null when unreadable.</param>
        internal static PidStepOutcome DecidePidStep(
            bool candidateUsable, string recordedGuid, string liveGuid)
        {
            if (!candidateUsable) return PidStepOutcome.NoCandidate;
            return ClassifyPidGuidGate(recordedGuid, liveGuid) == PidGuidGateDifferentLaunch
                ? PidStepOutcome.RefuseDifferentLaunch
                : PidStepOutcome.Accept;
        }

        /// <summary>
        /// The PID step's guid-gate outcome as one stable token, pure so the four readings
        /// can be pinned headlessly against the same function production logs.
        /// <see cref="PidGuidGateDifferentLaunch"/> is the ONLY refusing one; both
        /// unknown-side readings and the same-launch reading accept, which is the
        /// VesselLaunchIdentity contract (unknown means "no evidence", never "differs").
        /// </summary>
        internal static string ClassifyPidGuidGate(string recordedGuid, string liveGuid)
        {
            if (VesselLaunchIdentity.GuidsConclusivelyDiffer(recordedGuid, liveGuid))
                return PidGuidGateDifferentLaunch;
            if (string.IsNullOrEmpty(VesselLaunchIdentity.NormalizeGuid(recordedGuid)))
                return "unknown-recorded";
            if (string.IsNullOrEmpty(VesselLaunchIdentity.NormalizeGuid(liveGuid)))
                return "unknown-live";
            return "same-launch";
        }

        /// <summary>A guid for a log line: the normalized value, or <c>&lt;unknown&gt;</c>.</summary>
        private static string GuidToken(string guid)
        {
            string normalized = VesselLaunchIdentity.NormalizeGuid(guid);
            return string.IsNullOrEmpty(normalized) ? "<unknown>" : normalized;
        }

        /// <summary>A rate-limit key part naming one endpoint: its identity and anchor.</summary>
        internal static string EndpointLogKey(RouteEndpoint endpoint)
        {
            return endpoint.VesselPersistentId.ToString(CultureInfo.InvariantCulture)
                + "/" + endpoint.RootPartUId.ToString(CultureInfo.InvariantCulture)
                + "@" + endpoint.Latitude.ToString("R", CultureInfo.InvariantCulture)
                + "," + endpoint.Longitude.ToString("R", CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// The one-vessel guard's refusal line, pure so a test pins it. Info: a lost endpoint
        /// the guard keeps lost is something the player will ask about.
        /// </summary>
        internal static string FormatOtherEndpointRefusal(
            RouteEndpoint endpoint, int skipped, uint firstSkippedPid,
            bool resolvedElsewhere, uint resolvedPid)
        {
            return "Endpoint proximity other-endpoint excluded: skipped="
                + skipped.ToString(CultureInfo.InvariantCulture)
                + " pid=" + firstSkippedPid.ToString(CultureInfo.InvariantCulture)
                + " reason=route-other-endpoint"
                + " endpointPid=" + endpoint.VesselPersistentId.ToString(CultureInfo.InvariantCulture)
                + " body=" + (string.IsNullOrEmpty(endpoint.BodyName) ? "<none>" : endpoint.BodyName)
                + (resolvedElsewhere
                    ? " resolvedPid=" + resolvedPid.ToString(CultureInfo.InvariantCulture)
                    : " - a vessel another endpoint of this route is bound to is never a"
                      + " substitute; the endpoint stays lost");
        }

        /// <summary>
        /// Pure surface-fallback search. Takes the endpoint's world position +
        /// body name and a flat list of candidate vessel snapshots; picks the
        /// closest surface-classified candidate within
        /// <paramref name="radiusMeters"/> whose PID is not in
        /// <paramref name="excludePids"/>. <c>out vessel</c> may be null when
        /// the snapshot has no live <c>Vessel</c> reference (pure-test mode);
        /// production callers always populate it. <c>out pickedPid</c> exposes
        /// the chosen snapshot's <see cref="SurfaceVesselSnapshot.PersistentId"/>
        /// for diagnostic clarity and pure-test assertions; it is <c>0</c> on
        /// every miss path.
        /// </summary>
        internal static bool TrySurfaceFallbackPure(
            Vector3d endpointWorldPos,
            string bodyName,
            IReadOnlyList<SurfaceVesselSnapshot> liveSnapshots,
            HashSet<uint> excludePids,
            double radiusMeters,
            out Vessel vessel,
            out uint pickedPid,
            out string reason)
        {
            return TrySurfaceFallbackPure(
                endpointWorldPos, bodyName, liveSnapshots, excludePids,
                null, null, radiusMeters,
                out vessel, out pickedPid, out _, out _, out _, out _, out reason);
        }

        /// <summary>
        /// The full surface-fallback search: the overload above plus the ROUTE-OWN-TRANSPORT
        /// exclusion and the two diagnostics the transfer path needs.
        ///
        /// <para><paramref name="excludeTransports"/> carries the identities of the owning
        /// route's transports (guid-first, pid-fallback via
        /// <see cref="RouteEndpointTransfer.IsRouteTransport"/>). A route's own carrier parked
        /// back at the dock is routinely the NEAREST surface vessel to the recorded
        /// coordinates, so without this the "the depot was rebuilt here" branch would hand the
        /// route's cargo to the route itself. Excluded candidates are counted in
        /// <paramref name="transportCandidatesSkipped"/> so the caller can log them, and when
        /// an exclusion is the reason nothing was found the miss carries its own token
        /// (<c>no-candidate-after-transport-exclusion</c>) rather than the generic one.</para>
        ///
        /// <para><paramref name="pickedDistanceMeters"/> is the winning candidate's distance
        /// (0 on every miss path), reported so the transfer log names how far the substitute
        /// stood from the recorded dock point.</para>
        ///
        /// <para><paramref name="otherEndpoints"/> carries the identities the OTHER endpoints
        /// of the owning routes are bound to (<see cref="RouteEndpointTransfer.CollectOtherEndpointIdentities"/>):
        /// a candidate that is one of them is skipped and counted in
        /// <paramref name="otherEndpointCandidatesSkipped"/> (the first such pid in
        /// <paramref name="firstOtherEndpointSkippedPid"/>), so a route never loads from and
        /// delivers into one craft. When that exclusion alone explains the miss, the miss
        /// carries <c>no-candidate-after-other-endpoint-exclusion</c>; when a transport was
        /// also skipped the transport token wins, as it did before the guard.</para>
        /// </summary>
        internal static bool TrySurfaceFallbackPure(
            Vector3d endpointWorldPos,
            string bodyName,
            IReadOnlyList<SurfaceVesselSnapshot> liveSnapshots,
            HashSet<uint> excludePids,
            IReadOnlyList<RouteEndpointTransfer.VesselIdentity> excludeTransports,
            IReadOnlyList<RouteEndpointTransfer.EndpointIdentity> otherEndpoints,
            double radiusMeters,
            out Vessel vessel,
            out uint pickedPid,
            out double pickedDistanceMeters,
            out int transportCandidatesSkipped,
            out int otherEndpointCandidatesSkipped,
            out uint firstOtherEndpointSkippedPid,
            out string reason)
        {
            vessel = null;
            pickedPid = 0u;
            pickedDistanceMeters = 0.0;
            transportCandidatesSkipped = 0;
            otherEndpointCandidatesSkipped = 0;
            firstOtherEndpointSkippedPid = 0u;
            reason = string.Empty;

            if (liveSnapshots == null || liveSnapshots.Count == 0)
            {
                reason = "no-live-vessels";
                return false;
            }

            int bestIdx = -1;
            double bestDist = double.MaxValue;
            for (int i = 0; i < liveSnapshots.Count; i++)
            {
                SurfaceVesselSnapshot snap = liveSnapshots[i];

                // Body match (case-sensitive — KSP body names are stable).
                if (snap.BodyName != bodyName)
                    continue;

                // Surface-class situations only.
                if (!IsSurfaceSituation(snap.Situation))
                    continue;

                // Exclude ghosts.
                if (excludePids != null && excludePids.Contains(snap.PersistentId))
                    continue;

                // Exclude the route's own transport (operator ruling 2026-09-04).
                if (RouteEndpointTransfer.IsRouteTransport(
                        snap.PersistentId, snap.LaunchGuid, excludeTransports, out _))
                {
                    transportCandidatesSkipped++;
                    continue;
                }

                // Exclude a vessel another endpoint of the same route is bound to.
                if (RouteEndpointTransfer.IsOtherRouteEndpoint(
                        snap.PersistentId, snap.LaunchGuid, snap.RootPartFlightId,
                        otherEndpoints, out _))
                {
                    if (otherEndpointCandidatesSkipped == 0)
                        firstOtherEndpointSkippedPid = snap.PersistentId;
                    otherEndpointCandidatesSkipped++;
                    continue;
                }

                double dist = (snap.WorldPosition - endpointWorldPos).magnitude;
                if (dist < bestDist)
                {
                    bestDist = dist;
                    bestIdx = i;
                }
            }

            if (bestIdx < 0)
            {
                reason = transportCandidatesSkipped > 0
                    ? "no-candidate-after-transport-exclusion"
                    : otherEndpointCandidatesSkipped > 0
                        ? "no-candidate-after-other-endpoint-exclusion"
                        : "no-surface-candidate";
                return false;
            }
            if (bestDist > radiusMeters)
            {
                reason = "no-vessel-within-radius";
                return false;
            }

            vessel = liveSnapshots[bestIdx].Vessel;
            pickedPid = liveSnapshots[bestIdx].PersistentId;
            pickedDistanceMeters = bestDist;
            return true;
        }

        /// <summary>
        /// Pure root-part identity search, in TWO passes over the same launch-unique key.
        ///
        /// <para>PASS 1, the ordinary one: the vessel whose OWN ROOT part flightID equals
        /// <paramref name="rootPartUId"/>.</para>
        ///
        /// <para>PASS 2, THE DOCKED COMPOSITE (2026-09-06,
        /// ROUTE-ENDPOINT-TRANSFER-DOCKED-DOMINANT-PARTNER): the vessel whose PART SET
        /// CONTAINS that flightID. <c>Part.Couple</c> merges two craft into the DOMINANT
        /// half's <c>Vessel</c> - higher <c>VesselType</c>, then heavier, then larger guid
        /// (<c>Vessel.GetDominantVessel</c>) - and the absorbed half's parts are RE-PARENTED,
        /// never renumbered. So while a dominant visitor is docked to a base the base is no
        /// vessel's root, its own pid is gone from <c>FlightGlobals</c>, and pass 1 alone
        /// would lose it for exactly as long as the pair stays docked; the walk would fall to
        /// proximity, land on the composite, and REBIND the route to the visitor, which then
        /// undocks and flies away with it. A part flightID is launch-unique, so a vessel
        /// carrying it IS the physical craft that holds the recorded endpoint. The resolver
        /// returns the whole composite; which of its parts a delivery or debit may touch is
        /// decided afterwards by <see cref="RouteEndpointPartScope"/>, which keeps the
        /// endpoint's own parts and leaves the docked partner's alone.</para>
        ///
        /// <para>PASS ORDER IS THE CONTRACT and it is not symmetric: an own-root match beats a
        /// contains match everywhere, so the MIRROR case (the destination dominates the merge)
        /// resolves through pass 1 exactly as before and the two directions land on the same
        /// composite. Pass 2 runs only when pass 1 found nothing at all.</para>
        ///
        /// <para>A zero <paramref name="rootPartUId"/> never matches (it is the "unknown"
        /// sentinel, and a snapshot that could not supply a root id also carries 0 - so
        /// admitting it would pair every unknown with every other unknown). Two vessels
        /// carrying one root flightID is impossible in a healthy save; if it happens the
        /// FIRST is taken and the reason token records the collision so a log names it.
        /// <paramref name="reason"/> also names WHICH pass resolved
        /// (<c>docked-composite-match</c>), so an operator can tell a base standing on its own
        /// from one currently inside a merged craft.</para>
        /// </summary>
        internal static bool TryRootPartMatchPure(
            uint rootPartUId,
            IReadOnlyList<RootIdVesselSnapshot> snapshots,
            HashSet<uint> excludePids,
            out Vessel vessel,
            out uint pickedPid,
            out uint collidingPid,
            out string reason)
        {
            vessel = null;
            pickedPid = 0u;
            collidingPid = 0u;
            reason = string.Empty;

            if (rootPartUId == 0u)
            {
                reason = "root-id-unknown";
                return false;
            }
            if (snapshots == null || snapshots.Count == 0)
            {
                reason = "no-root-candidate";
                return false;
            }

            int found = 0;
            int firstIdx = -1;
            int secondIdx = -1;
            for (int i = 0; i < snapshots.Count; i++)
            {
                if (snapshots[i].RootPartFlightId != rootPartUId) continue;
                if (excludePids != null && excludePids.Contains(snapshots[i].PersistentId)) continue;
                found++;
                if (firstIdx < 0) firstIdx = i;
                else if (secondIdx < 0) secondIdx = i;
            }

            if (firstIdx >= 0)
            {
                vessel = snapshots[firstIdx].Vessel;
                pickedPid = snapshots[firstIdx].PersistentId;
                if (found > 1)
                {
                    collidingPid = snapshots[secondIdx].PersistentId;
                    reason = "root-match-ambiguous";
                }
                return true;
            }

            // PASS 2: the recorded root part is aboard some vessel without being its root.
            int compositeFound = 0;
            int compositeFirst = -1;
            int compositeSecond = -1;
            for (int i = 0; i < snapshots.Count; i++)
            {
                IReadOnlyList<uint> parts = snapshots[i].PartFlightIds;
                if (parts == null || parts.Count == 0) continue;
                if (excludePids != null && excludePids.Contains(snapshots[i].PersistentId)) continue;

                bool carries = false;
                for (int p = 0; p < parts.Count; p++)
                {
                    if (parts[p] != rootPartUId) continue;
                    carries = true;
                    break;
                }
                if (!carries) continue;

                compositeFound++;
                if (compositeFirst < 0) compositeFirst = i;
                else if (compositeSecond < 0) compositeSecond = i;
            }

            if (compositeFirst < 0)
            {
                reason = "no-root-match";
                return false;
            }

            vessel = snapshots[compositeFirst].Vessel;
            pickedPid = snapshots[compositeFirst].PersistentId;
            reason = compositeFound > 1 ? "docked-composite-match-ambiguous" : "docked-composite-match";
            if (compositeFound > 1)
                collidingPid = snapshots[compositeSecond].PersistentId;
            return true;
        }

        /// <summary>
        /// Convert the live <see cref="FlightGlobals.Vessels"/> list to root-part
        /// snapshots. Unloaded vessels have no instantiated <c>rootPart</c>, so the root
        /// flightID comes from the <c>ProtoVessel</c>'s own root snapshot - without that
        /// half an unloaded depot (the normal state of a depot at dispatch time) would
        /// never match. NOT filtered by body or situation: identity does not depend on
        /// where the vessel is.
        ///
        /// <para>The PART SET is collected only when <paramref name="includePartSets"/> - the
        /// docked-composite pass needs it and nothing else does, and this method runs every
        /// frame the Logistics window draws a route, so a per-vessel list allocation on the
        /// common path would be a per-frame cost for a pass that almost never runs. Read
        /// live-parts-first / proto-second for the same reason the root is: at dispatch time
        /// the depot is normally unloaded.</para>
        /// </summary>
        private static List<RootIdVesselSnapshot> BuildRootIdSnapshots(
            IReadOnlyList<Vessel> liveVessels,
            bool includePartSets)
        {
            var snapshots = new List<RootIdVesselSnapshot>();
            if (liveVessels == null) return snapshots;

            for (int i = 0; i < liveVessels.Count; i++)
            {
                Vessel v = liveVessels[i];
                if (v == null) continue;
                snapshots.Add(new RootIdVesselSnapshot
                {
                    PersistentId = v.persistentId,
                    RootPartFlightId = ResolveRootPartFlightId(v),
                    PartFlightIds = includePartSets ? ResolvePartFlightIds(v) : null,
                    Vessel = v,
                });
            }

            return snapshots;
        }

        /// <summary>
        /// Every part flightID on the vessel: live parts first, the <c>ProtoVessel</c>'s part
        /// snapshots second, null when neither can supply any. Defensive for the same reason
        /// <see cref="ResolveRootPartFlightId"/> is - a stock-side null during scene teardown
        /// must surface as an endpoint miss, never a crash.
        /// </summary>
        private static List<uint> ResolvePartFlightIds(Vessel v)
        {
            if (v == null) return null;
            try
            {
                if (v.parts != null && v.parts.Count > 0)
                {
                    var ids = new List<uint>(v.parts.Count);
                    for (int i = 0; i < v.parts.Count; i++)
                    {
                        Part p = v.parts[i];
                        if (p != null) ids.Add(p.flightID);
                    }
                    return ids;
                }

                ProtoVessel pv = v.protoVessel;
                if (pv?.protoPartSnapshots == null || pv.protoPartSnapshots.Count == 0) return null;
                var protoIds = new List<uint>(pv.protoPartSnapshots.Count);
                for (int i = 0; i < pv.protoPartSnapshots.Count; i++)
                {
                    ProtoPartSnapshot snap = pv.protoPartSnapshots[i];
                    if (snap != null) protoIds.Add(snap.flightID);
                }
                return protoIds;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// The vessel's ROOT part flightID: live part first, proto snapshot second, 0 when
        /// neither can supply one. Internal because the transfer path stamps it onto a rebound
        /// endpoint (a flightID is launch-unique where a persistentId is craft-baked, so the
        /// next cycle resolves at the root-part step instead of walking to proximity again).
        /// </summary>
        internal static uint ResolveRootPartFlightId(Vessel v)
        {
            if (v == null) return 0u;
            try
            {
                if (v.rootPart != null)
                    return v.rootPart.flightID;
                ProtoVessel pv = v.protoVessel;
                if (pv?.protoPartSnapshots == null) return 0u;
                int rootIndex = pv.rootIndex;
                if (rootIndex < 0 || rootIndex >= pv.protoPartSnapshots.Count) return 0u;
                return pv.protoPartSnapshots[rootIndex]?.flightID ?? 0u;
            }
            catch
            {
                // Defensive, same rationale as ResolveByPid: a stock-side null during
                // scene teardown surfaces as an endpoint miss, not a crash.
                return 0u;
            }
        }

        /// <summary>
        /// Convert the live <see cref="FlightGlobals.Vessels"/> list to a flat
        /// snapshot list filtered to the matching body. Encapsulates every
        /// <c>Vessel.*</c> field read so the pure path above stays KSP-free.
        /// </summary>
        private static List<SurfaceVesselSnapshot> BuildSurfaceSnapshots(
            IReadOnlyList<Vessel> liveVessels,
            string bodyName)
        {
            var snapshots = new List<SurfaceVesselSnapshot>();
            if (liveVessels == null) return snapshots;

            for (int i = 0; i < liveVessels.Count; i++)
            {
                Vessel v = liveVessels[i];
                if (v == null) continue;
                if (v.mainBody == null) continue;
                if (v.mainBody.bodyName != bodyName) continue;
                if (!IsSurfaceSituation(v.situation)) continue;

                snapshots.Add(new SurfaceVesselSnapshot
                {
                    PersistentId = v.persistentId,
                    LaunchGuid = RouteEndpointTransfer.TryReadLaunchGuid(v),
                    RootPartFlightId = ResolveRootPartFlightId(v),
                    BodyName = v.mainBody.bodyName,
                    Situation = v.situation,
                    WorldPosition = v.GetWorldPos3D(),
                    Vessel = v,
                });
            }

            return snapshots;
        }

        private static bool IsSurfaceSituation(Vessel.Situations situation)
        {
            return situation == Vessel.Situations.LANDED
                || situation == Vessel.Situations.SPLASHED
                || situation == Vessel.Situations.PRELAUNCH;
        }

        /// <summary>
        /// The live vessel the endpoint names by IDENTITY alone, or null: the root part and the
        /// guid-gated pid steps of <see cref="TryResolveEndpoint"/> in the same order, without the
        /// positional step (which rebinds the route), the docked-composite pass (a merged craft
        /// carries another name) or the log lines. For display names
        /// (<see cref="RouteEndpointNames"/>); a delivery resolves through TryResolveEndpoint.
        /// </summary>
        internal static Vessel FindByIdentity(RouteEndpoint endpoint)
        {
            HashSet<uint> ghostPids = GhostMapPresence.GhostOrDronePidSet();
            EndpointResolutionStep step = EndpointResolutionStep.None;
            while ((step = NextEndpointStep(step, endpoint.RootPartUId != 0u,
                       endpoint.VesselPersistentId != 0u, proximityEligible: false))
                   != EndpointResolutionStep.None)
            {
                if (step == EndpointResolutionStep.RootPart)
                {
                    List<Vessel> vessels = FlightGlobals.Vessels;
                    for (int i = 0; vessels != null && i < vessels.Count; i++)
                    {
                        Vessel v = vessels[i];
                        if (v != null && ResolveRootPartFlightId(v) == endpoint.RootPartUId
                            && !ghostPids.Contains(v.persistentId))
                            return v;
                    }
                    continue;
                }
                Vessel byPid = ResolveByPid(endpoint.VesselPersistentId);
                bool usable = byPid != null && !ghostPids.Contains(byPid.persistentId);
                string liveGuid = usable ? RouteEndpointTransfer.TryReadLaunchGuid(byPid) : null;
                if (DecidePidStep(usable, endpoint.LaunchGuid, liveGuid) == PidStepOutcome.Accept)
                    return byPid;
            }
            return null;
        }

        /// <summary>The live vessel that carries the part <paramref name="rootPartUId"/> as one of its
        /// own (the endpoint is docked to a ship whose name the pair took), or null. Allocates nothing.</summary>
        internal static Vessel FindCarrying(uint rootPartUId)
        {
            List<Vessel> vessels = rootPartUId != 0u ? FlightGlobals.Vessels : null;
            for (int i = 0; vessels != null && i < vessels.Count; i++)
            {
                Vessel v = vessels[i];
                if (v == null || GhostMapPresence.IsGhostOrDroneVessel(v.persistentId))
                    continue;
                for (int p = 0; v.parts != null && p < v.parts.Count; p++)
                    if (v.parts[p] != null && v.parts[p].flightID == rootPartUId)
                        return v;
                List<ProtoPartSnapshot> snaps = v.parts == null || v.parts.Count == 0 ? v.protoVessel?.protoPartSnapshots : null;
                for (int p = 0; snaps != null && p < snaps.Count; p++)
                    if (snaps[p] != null && snaps[p].flightID == rootPartUId)
                        return v;
            }
            return null;
        }

        private static Vessel ResolveByPid(uint pid)
        {
            try
            {
                // FlightGlobals.FindVessel is an O(1) wrapper around
                // FlightGlobals.PersistentVesselIds (matches the canonical
                // GhostMapPresence pattern).
                if (FlightGlobals.fetch != null
                    && FlightGlobals.FindVessel(pid, out Vessel found))
                {
                    return found;
                }
            }
            catch
            {
                // Defensive: a stock-side null-deref during scene teardown should
                // surface as a benign endpoint-miss rather than a hard crash.
            }
            return null;
        }

        /// <summary>
        /// Current UT for the transfer log line. Defensive for the same reason the probes
        /// above are: a resolution can run while <c>Planetarium</c> is mid-teardown, and a
        /// missing timestamp must not cost the rebind.
        /// </summary>
        private static double ReadUniversalTime()
        {
            try
            {
                return Planetarium.GetUniversalTime();
            }
            catch
            {
                return 0.0;
            }
        }

        private static CelestialBody ResolveBodyByName(string bodyName)
        {
            if (string.IsNullOrEmpty(bodyName)) return null;
            if (FlightGlobals.Bodies == null) return null;
            for (int i = 0; i < FlightGlobals.Bodies.Count; i++)
            {
                CelestialBody body = FlightGlobals.Bodies[i];
                if (body != null && body.bodyName == bodyName)
                    return body;
            }
            return null;
        }
    }
}
