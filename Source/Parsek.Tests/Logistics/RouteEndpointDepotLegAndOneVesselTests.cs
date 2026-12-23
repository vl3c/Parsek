using System.Collections.Generic;
using Parsek;
using Parsek.Logistics;
using Parsek.Tests.Generators;
using UnityEngine;
using Xunit;

namespace Parsek.Tests.Logistics
{
    /// <summary>
    /// The two endpoint-transfer defects from the owner's Steam career (2026-12-13):
    ///
    /// <para>ROUTE-ENDPOINT-DEPOT-LEG-COUNTED-AS-TRANSPORT: the transport set was every source
    /// recording's vessel, so the depot's own leg after the transport undocked from it (and
    /// the dock-merged child at a stop whose vessel dominated the merge) counted as the
    /// route's carrier. After a rewind respawned the depot, the respawn's link row pointed at
    /// that leg and the depot was skipped as <c>route-own-transport</c>.</para>
    ///
    /// <para>ROUTE-ENDPOINT-PROXIMITY-REBINDS-BOTH-ENDS-TO-ONE-VESSEL: the proximity step
    /// rebound a route's origin AND its only stop to one rover, so the route loaded from and
    /// delivered into the same craft and was held DestinationFull forever.</para>
    ///
    /// <para>The ids, pids and guids below are the Steam save's (route 38267d19, tree
    /// 0537633b), so every cell reads as the case it reproduces.</para>
    /// </summary>
    [Collection("Sequential")]
    public class RouteEndpointDepotLegAndOneVesselTests : System.IDisposable
    {
        private const string Body = "Kerbin";

        // Fuel Transporter 2, the route's transport.
        private const uint TransportPid = 3433562564u;
        private const string TransportGuid = "acf45c8255a64a378b7e9e8a527bd2ee";
        // The pickup depot as the window saw it at the dock (the composite "Fuel Rover 1").
        private const uint DepotAtDockPid = 806467860u;
        private const uint DepotRootPartUId = 2336585932u;
        private const string DepotAtDockGuid = "86d6e848c5d94e81ada569c1feb34775";
        // The depot's own leg after the transport undocked from it (recording 0e08c8c8).
        private const uint DepotLegPid = 3340807685u;
        private const string DepotLegGuid = "f5cbea9199f0422084f8b93adf2bccda";
        // The depot Parsek respawned after the rewind.
        private const uint DepotRespawnPid = 364730224u;
        private const string DepotRespawnGuid = "1f0a3e7f00000000000000000000aaaa";
        // The destination, "Fuel Depot 1".
        private const uint DestinationPid = 2326610345u;
        private const uint DestinationRootPartUId = 582927194u;
        private const string DestinationGuid = "107d52c6b2404d649994943461662d22";
        // The rover launched from the runway (the same craft file as the destination).
        private const uint RoverPid = 2326610345u;
        private const uint RoverRootPartUId = 1936102670u;
        private const string RoverGuid = "07f6609b8a494afda21a27ebfff38203";

        private readonly List<string> logLines = new List<string>();

        public RouteEndpointDepotLegAndOneVesselTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.ScreenMessageSinkForTesting = (msg, _) => { };
            VesselNameStore.ResetForTesting();
        }

        public void Dispose()
        {
            VesselNameStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        // -----------------------------------------------------------------
        // Fixtures
        // -----------------------------------------------------------------

        private static RouteEndpoint Endpoint(uint pid, uint root, string guid, double lat, double lon)
        {
            return new RouteEndpoint
            {
                VesselPersistentId = pid,
                RootPartUId = root,
                LaunchGuid = guid,
                BodyName = Body,
                Latitude = lat,
                Longitude = lon,
                Altitude = 65.6,
                IsSurface = true,
            };
        }

        private static RouteEndpoint PickupDepotEndpoint()
            => Endpoint(DepotAtDockPid, DepotRootPartUId, DepotAtDockGuid, -0.0106, -74.7253);

        private static RouteEndpoint DestinationEndpoint()
            => Endpoint(DestinationPid, DestinationRootPartUId, DestinationGuid, -0.0919, -74.7266);

        private static RouteStop Stop(RouteEndpoint endpoint, bool pickup)
        {
            var stop = new RouteStop
            {
                Endpoint = endpoint,
                ConnectionKind = RouteConnectionKind.DockingPort,
                SegmentIndexBefore = 0,
            };
            if (pickup)
                stop.PickupManifest = new Dictionary<string, double> { { "LiquidFuel", 67.5 } };
            else
                stop.DeliveryManifest = new Dictionary<string, double> { { "LiquidFuel", 45.9 } };
            return stop;
        }

        private static RouteConnectionWindow Window(RouteEndpoint atDock)
        {
            return new RouteConnectionWindow
            {
                WindowId = "dock-1-target-" + atDock.VesselPersistentId,
                DockUT = 1.0,
                UndockUT = 2.0,
                TransferTargetVesselPid = atDock.VesselPersistentId,
                EndpointRootPartUId = atDock.RootPartUId,
                EndpointAtDock = atDock,
            };
        }

        /// <summary>The untrimmed Fuel Transporter 2 route and its four source recordings.</summary>
        private static Route SteamRoute(out Dictionary<string, Recording> recordings, bool withProof = true)
        {
            Route route = new RouteFixtureBuilder()
                .WithId("38267d19fa6e45a8a3d1a0b8776f4ac2")
                .WithName("Fuel Transporter 2")
                .WithStop(Stop(PickupDepotEndpoint(), pickup: true))
                .WithStop(Stop(DestinationEndpoint(), pickup: false))
                .WithSourceRef(new RouteSourceRef { RecordingId = "88ebb3bb" })
                .WithSourceRef(new RouteSourceRef { RecordingId = "18b80535" })
                .WithSourceRef(new RouteSourceRef { RecordingId = "0e08c8c8" })
                .WithSourceRef(new RouteSourceRef { RecordingId = "ccc82483" })
                .Build();

            var dockedAtDepot = new Recording
            {
                RecordingId = "18b80535",
                VesselPersistentId = TransportPid,
                RecordedVesselGuid = TransportGuid,
                RouteConnectionWindows = new List<RouteConnectionWindow> { Window(PickupDepotEndpoint()) },
            };
            if (withProof)
            {
                dockedAtDepot.RouteOriginProof = new RouteOriginProof
                {
                    StartDockedOriginVesselPid = DepotLegPid,
                    StartDockedOriginVesselGuid = DepotLegGuid,
                    StartDockedOriginRootPartUId = DepotRootPartUId,
                };
            }

            recordings = new Dictionary<string, Recording>
            {
                {
                    "88ebb3bb",
                    new Recording { RecordingId = "88ebb3bb", VesselPersistentId = TransportPid, RecordedVesselGuid = TransportGuid }
                },
                { "18b80535", dockedAtDepot },
                {
                    "0e08c8c8",
                    new Recording { RecordingId = "0e08c8c8", VesselPersistentId = DepotLegPid, RecordedVesselGuid = DepotLegGuid }
                },
                {
                    // The dock-merged child at the destination: the depot dominated the merge,
                    // so the recording's vessel IS the destination.
                    "ccc82483",
                    new Recording
                    {
                        RecordingId = "ccc82483",
                        VesselPersistentId = DestinationPid,
                        RecordedVesselGuid = DestinationGuid,
                        RouteConnectionWindows = new List<RouteConnectionWindow> { Window(DestinationEndpoint()) },
                    }
                },
            };
            return route;
        }

        private static System.Func<string, Recording> Lookup(Dictionary<string, Recording> recordings)
            => id => recordings.TryGetValue(id, out Recording rec) ? rec : null;

        private static RouteEndpointResolver.SurfaceVesselSnapshot Snap(
            uint pid, string guid, uint root, double x)
        {
            return new RouteEndpointResolver.SurfaceVesselSnapshot
            {
                PersistentId = pid,
                LaunchGuid = guid,
                RootPartFlightId = root,
                BodyName = Body,
                Situation = Vessel.Situations.LANDED,
                WorldPosition = new Vector3d(x, 0, 0),
                Vessel = null,
            };
        }

        // -----------------------------------------------------------------
        // ROUTE-ENDPOINT-DEPOT-LEG-COUNTED-AS-TRANSPORT
        // -----------------------------------------------------------------

        // catches: the defect itself. The depot's post-undock leg and the destination's
        // dock-merged child were counted as the route's transport; only Fuel Transporter 2
        // flies the route.
        [Fact]
        public void TransportSet_SteamRoute_HoldsTheTransportOnly()
        {
            Route route = SteamRoute(out var recordings);

            List<RouteEndpointTransfer.VesselIdentity> transports =
                RouteEndpointTransfer.CollectTransportIdentities(route, Lookup(recordings), out int skipped);

            Assert.Single(transports);
            Assert.Equal(TransportPid, transports[0].Pid);
            Assert.Equal(TransportGuid, transports[0].LaunchGuid);
            Assert.Equal(2, skipped);
        }

        // catches: the rule depending on the origin proof alone. A depot leg whose recording
        // carries no proof is still the depot when its guid continues the window's endpoint
        // guid through the undock link row (an undock re-keys the depot half).
        [Fact]
        public void TransportSet_DepotLegLinkedToTheWindowEndpoint_IsNotATransport()
        {
            Route route = SteamRoute(out var recordings, withProof: false);
            // Without the link row the leg has no endpoint evidence and stays a transport.
            List<RouteEndpointTransfer.VesselIdentity> before =
                RouteEndpointTransfer.CollectTransportIdentities(route, Lookup(recordings), out int skippedBefore);
            Assert.Equal(2, before.Count);
            Assert.Equal(1, skippedBefore);

            Assert.True(VesselNameStore.AddLink(
                DepotLegGuid, DepotAtDockGuid, VesselIdentityLinkKind.UndockReturn, "test"));

            List<RouteEndpointTransfer.VesselIdentity> after =
                RouteEndpointTransfer.CollectTransportIdentities(route, Lookup(recordings), out int skippedAfter);
            Assert.Single(after);
            Assert.Equal(TransportPid, after[0].Pid);
            Assert.Equal(2, skippedAfter);
        }

        // catches: the mirror direction on a relay (the shape of `rover-relay-c-recorded`).
        // There the dock-merged leg at stop 0 is the DEPOT's (B kept its pid), and its origin
        // proof names the other side of that dock: the transport C. Reading every proof as an
        // endpoint would drop C, the route's only carrier. The proof counts only when its
        // root part is an endpoint's root, and C's root is not.
        [Fact]
        public void TransportSet_RelayDepotLegProofNamingTheTransport_KeepsTheTransport()
        {
            const uint bPid = 90564594u, bRoot = 1111u;
            const string bGuid = "389423171250456faca0cd7ec134bc94";
            const uint cPid = 612987736u, cRoot = 3466447829u;
            const string cGuid = "f5b1164112844e4fa2cbcd5dc292dc92";
            RouteEndpoint b = Endpoint(bPid, bRoot, bGuid, -0.133, -74.7265);

            Route route = new RouteFixtureBuilder()
                .WithId("route-relay")
                .WithStop(Stop(b, pickup: true))
                .WithSourceRef(new RouteSourceRef { RecordingId = "39ac117a" })
                .WithSourceRef(new RouteSourceRef { RecordingId = "5c847692" })
                .Build();
            var recordings = new Dictionary<string, Recording>
            {
                {
                    "39ac117a",
                    new Recording
                    {
                        RecordingId = "39ac117a",
                        VesselPersistentId = bPid,
                        RecordedVesselGuid = bGuid,
                        RouteConnectionWindows = new List<RouteConnectionWindow> { Window(b) },
                        RouteOriginProof = new RouteOriginProof
                        {
                            StartDockedOriginVesselPid = cPid,
                            StartDockedOriginVesselGuid = cGuid,
                            StartDockedOriginRootPartUId = cRoot,
                        },
                    }
                },
                {
                    "5c847692",
                    new Recording { RecordingId = "5c847692", VesselPersistentId = cPid, RecordedVesselGuid = cGuid }
                },
            };

            List<RouteEndpointTransfer.VesselIdentity> transports =
                RouteEndpointTransfer.CollectTransportIdentities(route, Lookup(recordings), out int skipped);

            Assert.Single(transports);
            Assert.Equal(cPid, transports[0].Pid);
            Assert.Equal(1, skipped); // B's own leg
        }

        // catches: the rule needing a guid the older windows never stored. The committed
        // relay fixture's windows carry the dock target's pid only (no guid, no root part),
        // and its stop endpoint has no guid either; B's dock-merged leg still names B as its
        // own window's dock target, which no transport can, and the legs sharing its
        // identity follow it out. C, the carrier, stays.
        [Fact]
        public void TransportSet_WindowsWithoutGuids_DockTargetLegIsNotATransport()
        {
            const uint bPid = 90564594u, cPid = 612987736u;
            const string bGuid = "389423171250456faca0cd7ec134bc94";
            const string cGuid = "f5b1164112844e4fa2cbcd5dc292dc92";
            RouteEndpoint bNoGuid = Endpoint(bPid, 0u, null, -0.133, -74.7265);
            var targetOnly = new RouteConnectionWindow
            {
                WindowId = "dock-155.82-target-90564594",
                DockUT = 155.82,
                UndockUT = 212.54,
                TransferTargetVesselPid = bPid,
            };

            Route route = new RouteFixtureBuilder()
                .WithId("route-relay-old")
                .WithStop(Stop(bNoGuid, pickup: true))
                .WithSourceRef(new RouteSourceRef { RecordingId = "8604fbc7" })
                .WithSourceRef(new RouteSourceRef { RecordingId = "39ac117a" })
                .WithSourceRef(new RouteSourceRef { RecordingId = "9fed706a" })
                .Build();
            var recordings = new Dictionary<string, Recording>
            {
                { "8604fbc7", new Recording { RecordingId = "8604fbc7", VesselPersistentId = cPid, RecordedVesselGuid = cGuid } },
                {
                    "39ac117a",
                    new Recording
                    {
                        RecordingId = "39ac117a", VesselPersistentId = bPid, RecordedVesselGuid = bGuid,
                        RouteConnectionWindows = new List<RouteConnectionWindow> { targetOnly },
                    }
                },
                { "9fed706a", new Recording { RecordingId = "9fed706a", VesselPersistentId = bPid, RecordedVesselGuid = bGuid } },
            };

            Assert.True(RouteEndpointTransfer.IsOwnDockTarget(recordings["39ac117a"]));
            Assert.False(RouteEndpointTransfer.IsOwnDockTarget(recordings["8604fbc7"]));

            List<RouteEndpointTransfer.VesselIdentity> transports =
                RouteEndpointTransfer.CollectTransportIdentities(route, Lookup(recordings), out int skipped);

            Assert.Single(transports);
            Assert.Equal(cPid, transports[0].Pid);
            Assert.Equal(2, skipped);
        }

        // catches: the mirror of the dock-target rule. The transport's own window names the
        // DEPOT's pid, never its own, so the carrier is never its own dock target.
        [Fact]
        public void IsOwnDockTarget_TransportWindow_IsFalse()
        {
            Route route = SteamRoute(out var recordings);
            Assert.False(RouteEndpointTransfer.IsOwnDockTarget(recordings["18b80535"]));
            Assert.False(RouteEndpointTransfer.IsOwnDockTarget(recordings["88ebb3bb"]));
            Assert.True(RouteEndpointTransfer.IsOwnDockTarget(recordings["ccc82483"]));
            Assert.NotNull(route);
        }

        // catches: the mirror direction - a rule loose enough to drop the CARRIER. A source
        // recording whose guid is unknown has no launch evidence and stays a transport, even
        // when its pid equals an endpoint's (same craft file).
        [Fact]
        public void TransportSet_UnknownGuidSamePidAsAnEndpoint_StaysATransport()
        {
            Route route = new RouteFixtureBuilder()
                .WithId("route-same-craft")
                .WithStop(Stop(DestinationEndpoint(), pickup: false))
                .WithSourceRef(new RouteSourceRef { RecordingId = "carrier" })
                .Build();
            var recordings = new Dictionary<string, Recording>
            {
                { "carrier", new Recording { RecordingId = "carrier", VesselPersistentId = DestinationPid, RecordedVesselGuid = null } },
            };

            List<RouteEndpointTransfer.VesselIdentity> transports =
                RouteEndpointTransfer.CollectTransportIdentities(route, Lookup(recordings), out int skipped);

            Assert.Single(transports);
            Assert.Equal(0, skipped);
        }

        // catches: the mirror direction - a same-craft relaunch of the destination flying as
        // the transport (same baked pid, different guid) dropped as if it were the depot.
        [Fact]
        public void TransportSet_SamePidDifferentGuidThanAnEndpoint_StaysATransport()
        {
            Route route = new RouteFixtureBuilder()
                .WithId("route-same-craft-2")
                .WithStop(Stop(DestinationEndpoint(), pickup: false))
                .WithSourceRef(new RouteSourceRef { RecordingId = "carrier" })
                .Build();
            var recordings = new Dictionary<string, Recording>
            {
                { "carrier", new Recording { RecordingId = "carrier", VesselPersistentId = DestinationPid, RecordedVesselGuid = RoverGuid } },
            };

            Assert.Single(RouteEndpointTransfer.CollectTransportIdentities(route, Lookup(recordings), out int skipped));
            Assert.Equal(0, skipped);
        }

        // catches: the Steam symptom end to end at the pure layer. After the rewind the depot
        // came back as a Parsek spawn whose link rows lead to the depot leg; it must now win
        // the proximity search for the pickup stop, while the transport's own respawn (closer
        // still) stays excluded.
        [Fact]
        public void Proximity_RespawnedDepotWins_TransportRespawnStillExcluded()
        {
            Route route = SteamRoute(out var recordings);
            const string transportRespawnGuid = "9999999999999999999999999999aaaa";
            Assert.True(VesselNameStore.AddLink(DepotLegGuid, DepotAtDockGuid, VesselIdentityLinkKind.UndockReturn, "test"));
            Assert.True(VesselNameStore.AddLink(DepotRespawnGuid, DepotLegGuid, VesselIdentityLinkKind.Spawn, "test"));
            Assert.True(VesselNameStore.AddLink(transportRespawnGuid, TransportGuid, VesselIdentityLinkKind.Spawn, "test"));

            List<RouteEndpointTransfer.VesselIdentity> transports =
                RouteEndpointTransfer.CollectTransportIdentities(route, Lookup(recordings), out _);
            var snapshots = new List<RouteEndpointResolver.SurfaceVesselSnapshot>
            {
                Snap(4000000001u, transportRespawnGuid, 11u, 0.5),
                Snap(DepotRespawnPid, DepotRespawnGuid, 3196671121u, 1.28),
            };

            bool ok = RouteEndpointResolver.TrySurfaceFallbackPure(
                new Vector3d(0, 0, 0), Body, snapshots,
                excludePids: null,
                excludeTransports: transports,
                otherEndpoints: null,
                radiusMeters: RouteOrchestrator.SurfaceProximityRadiusMeters,
                vessel: out Vessel _,
                pickedPid: out uint pickedPid,
                pickedDistanceMeters: out double distance,
                transportCandidatesSkipped: out int skipped,
                otherEndpointCandidatesSkipped: out int _,
                firstOtherEndpointSkippedPid: out uint _,
                reason: out string reason);

            Assert.True(ok, reason);
            Assert.Equal(DepotRespawnPid, pickedPid);
            Assert.Equal(1.28, distance, 3);
            Assert.Equal(1, skipped);
        }

        // A respawned origin depot's root part flightID and guid, and a second respawn's.
        private const uint DepotRespawnRootPartUId = 111u;
        private const uint DepotSecondRespawnPid = 364730999u;
        private const string DepotSecondRespawnGuid = "2f0a3e7f00000000000000000000bbbb";

        /// <summary>
        /// A START-DOCKED route: the transport starts docked at the depot (no cargo window at
        /// the origin), so the only depot evidence is the persisted origin and the transport
        /// recording's start-docked proof. Sources: the transport's start leg (proof naming
        /// the depot), the depot's own leg after the undock, and the transport docked at the
        /// destination.
        /// </summary>
        private static Route StartDockedRoute(out Dictionary<string, Recording> recordings)
        {
            Route route = new RouteFixtureBuilder()
                .WithId("route-start-docked")
                .WithOrigin(Endpoint(DepotLegPid, DepotRootPartUId, DepotLegGuid, -0.0106, -74.7253))
                .WithStop(Stop(DestinationEndpoint(), pickup: false))
                .WithSourceRef(new RouteSourceRef { RecordingId = "t-start" })
                .WithSourceRef(new RouteSourceRef { RecordingId = "depot-leg" })
                .WithSourceRef(new RouteSourceRef { RecordingId = "t-dest" })
                .Build();
            recordings = new Dictionary<string, Recording>
            {
                {
                    "t-start",
                    new Recording
                    {
                        RecordingId = "t-start",
                        VesselPersistentId = TransportPid,
                        RecordedVesselGuid = TransportGuid,
                        RouteOriginProof = new RouteOriginProof
                        {
                            StartDockedOriginVesselPid = DepotLegPid,
                            StartDockedOriginVesselGuid = DepotLegGuid,
                            StartDockedOriginRootPartUId = DepotRootPartUId,
                        },
                    }
                },
                {
                    "depot-leg",
                    new Recording { RecordingId = "depot-leg", VesselPersistentId = DepotLegPid, RecordedVesselGuid = DepotLegGuid }
                },
                {
                    "t-dest",
                    new Recording
                    {
                        RecordingId = "t-dest",
                        VesselPersistentId = TransportPid,
                        RecordedVesselGuid = TransportGuid,
                        RouteConnectionWindows = new List<RouteConnectionWindow> { Window(DestinationEndpoint()) },
                    }
                },
            };
            return route;
        }

        /// <summary>The first proximity transfer: the origin rebound to the depot's respawn.</summary>
        private static void RebindOriginToFirstRespawn(Route route)
        {
            Assert.True(VesselNameStore.AddLink(
                DepotRespawnGuid, DepotLegGuid, VesselIdentityLinkKind.Spawn, "test"));
            route.Origin = Endpoint(DepotRespawnPid, DepotRespawnRootPartUId, DepotRespawnGuid, -0.0106, -74.7253);
        }

        // catches: the start-docked depot evidence read only from the mutable origin. After the
        // first proximity transfer rebinds the origin to the depot's respawn (new pid, root
        // part and guid), the depot's own leg must stay out of the transport set, or the NEXT
        // rewind's respawn of the depot (its link row points at that leg) is refused as
        // route-own-transport: the original defect one rewind later.
        [Fact]
        public void TransportSet_OriginReboundToRespawn_ThenSecondRespawn_IsNotTheTransport()
        {
            Route route = StartDockedRoute(out var recordings);
            List<RouteEndpointTransfer.VesselIdentity> before =
                RouteEndpointTransfer.CollectTransportIdentities(route, Lookup(recordings), out int skippedBefore);
            Assert.Single(before);
            Assert.Equal(TransportPid, before[0].Pid);
            Assert.Equal(1, skippedBefore);

            RebindOriginToFirstRespawn(route);

            List<RouteEndpointTransfer.VesselIdentity> after =
                RouteEndpointTransfer.CollectTransportIdentities(route, Lookup(recordings), out int skippedAfter);
            Assert.Single(after);
            Assert.Equal(TransportPid, after[0].Pid);
            Assert.Equal(1, skippedAfter);

            // The next rewind respawns the depot again; its link row points at the depot leg.
            Assert.True(VesselNameStore.AddLink(
                DepotSecondRespawnGuid, DepotLegGuid, VesselIdentityLinkKind.Spawn, "test"));
            Assert.False(RouteEndpointTransfer.IsRouteTransport(
                DepotSecondRespawnPid, DepotSecondRespawnGuid, after, out string reason));
            Assert.Equal(string.Empty, reason);
        }

        // catches: the start-docked proof dropped once the origin's root part changed. The
        // proof's guid is joined to the rebound origin's guid through the spawn link, so the
        // proof still names the depot and its identity stays endpoint evidence.
        [Fact]
        public void EndpointIdentities_OriginReboundToRespawn_KeepTheStartDockedProof()
        {
            Route route = StartDockedRoute(out var recordings);
            RebindOriginToFirstRespawn(route);

            List<RouteEndpointTransfer.EndpointIdentity> endpoints =
                RouteEndpointTransfer.CollectRecordedEndpointIdentities(route, Lookup(recordings));

            Assert.Contains(endpoints, e => e.Pid == DepotLegPid
                && e.RootPartUId == DepotRootPartUId && e.LaunchGuid == DepotLegGuid);
            Assert.DoesNotContain(endpoints, e => e.Pid == TransportPid);
        }

        // catches: the mirror direction - a rule loosened enough to drop the CARRIER after an
        // origin rebind. The transport's legs stay in the set, so the transport's own respawn
        // is still route-own-transport; a source leg with an unknown guid stays a transport.
        [Fact]
        public void TransportSet_OriginReboundToRespawn_TransportRespawnStillExcluded()
        {
            Route route = StartDockedRoute(out var recordings);
            route.SourceRefs.Add(new RouteSourceRef { RecordingId = "no-guid" });
            recordings["no-guid"] = new Recording
            {
                RecordingId = "no-guid", VesselPersistentId = DepotLegPid, RecordedVesselGuid = null,
            };
            RebindOriginToFirstRespawn(route);
            const uint transportRespawnPid = 4000000001u;
            const string transportRespawnGuid = "9999999999999999999999999999aaaa";
            Assert.True(VesselNameStore.AddLink(
                transportRespawnGuid, TransportGuid, VesselIdentityLinkKind.Spawn, "test"));

            List<RouteEndpointTransfer.VesselIdentity> transports =
                RouteEndpointTransfer.CollectTransportIdentities(route, Lookup(recordings), out int skipped);

            Assert.Equal(2, transports.Count);
            Assert.Equal(TransportPid, transports[0].Pid);
            Assert.Equal(DepotLegPid, transports[1].Pid);
            Assert.Null(transports[1].LaunchGuid);
            Assert.Equal(1, skipped);
            Assert.True(RouteEndpointTransfer.IsRouteTransport(
                transportRespawnPid, transportRespawnGuid, transports, out string reason));
            Assert.Equal("route-own-transport", reason);
        }

        // -----------------------------------------------------------------
        // ROUTE-ENDPOINT-PROXIMITY-REBINDS-BOTH-ENDS-TO-ONE-VESSEL
        // -----------------------------------------------------------------

        // catches: the defect itself. The stop is lost and the only craft within reach is the
        // rover the origin was just rebound to: the stop must stay lost with its own token,
        // never bind to the rover.
        [Fact]
        public void Proximity_VesselBoundToTheOrigin_IsNeverTheStop()
        {
            RouteEndpoint origin = Endpoint(RoverPid, RoverRootPartUId, RoverGuid, -0.0108, -74.7253);
            RouteEndpoint stopEndpoint = DestinationEndpoint();
            Route route = new RouteFixtureBuilder()
                .WithId("route-one-vessel")
                .WithOrigin(origin)
                .WithStop(Stop(stopEndpoint, pickup: false))
                .Build();
            List<RouteEndpointTransfer.EndpointOwner> owners =
                RouteEndpointTransfer.FindOwners(new List<Route> { route }, stopEndpoint);
            List<RouteEndpointTransfer.EndpointIdentity> others =
                RouteEndpointTransfer.CollectOtherEndpointIdentities(owners, stopEndpoint);

            var snapshots = new List<RouteEndpointResolver.SurfaceVesselSnapshot>
            {
                Snap(RoverPid, RoverGuid, RoverRootPartUId, 48.0),
            };
            bool ok = RouteEndpointResolver.TrySurfaceFallbackPure(
                new Vector3d(0, 0, 0), Body, snapshots, null, null, others,
                RouteOrchestrator.SurfaceProximityRadiusMeters,
                out Vessel _, out uint pickedPid, out double _, out int transportsSkipped,
                out int otherSkipped, out uint otherPid, out string reason);

            Assert.False(ok);
            Assert.Equal(0u, pickedPid);
            Assert.Equal(0, transportsSkipped);
            Assert.Equal(1, otherSkipped);
            Assert.Equal(RoverPid, otherPid);
            Assert.Equal("no-candidate-after-other-endpoint-exclusion", reason);
        }

        // catches: a guard that blocks the stop entirely instead of skipping one candidate:
        // the next vessel within the radius still takes the stop.
        [Fact]
        public void Proximity_OtherEndpointSkipped_NextNearestWins()
        {
            RouteEndpoint origin = Endpoint(RoverPid, RoverRootPartUId, RoverGuid, -0.0108, -74.7253);
            RouteEndpoint stopEndpoint = DestinationEndpoint();
            Route route = new RouteFixtureBuilder()
                .WithId("route-one-vessel-2")
                .WithOrigin(origin)
                .WithStop(Stop(stopEndpoint, pickup: false))
                .Build();
            List<RouteEndpointTransfer.EndpointIdentity> others =
                RouteEndpointTransfer.CollectOtherEndpointIdentities(
                    RouteEndpointTransfer.FindOwners(new List<Route> { route }, stopEndpoint), stopEndpoint);

            var snapshots = new List<RouteEndpointResolver.SurfaceVesselSnapshot>
            {
                Snap(RoverPid, RoverGuid, RoverRootPartUId, 20.0),
                Snap(555u, "55555555555555555555555555555555", 556u, 70.0),
            };
            bool ok = RouteEndpointResolver.TrySurfaceFallbackPure(
                new Vector3d(0, 0, 0), Body, snapshots, null, null, others,
                RouteOrchestrator.SurfaceProximityRadiusMeters,
                out Vessel _, out uint pickedPid, out double distance, out int _,
                out int otherSkipped, out uint _, out string reason);

            Assert.True(ok, reason);
            Assert.Equal(555u, pickedPid);
            Assert.Equal(70.0, distance, 3);
            Assert.Equal(1, otherSkipped);
        }

        // catches: the transport token changing on a lane that already pins it (RS-1): when a
        // transport was skipped too, the miss keeps the transport token.
        [Fact]
        public void Proximity_TransportAndOtherEndpointBothSkipped_KeepsTheTransportToken()
        {
            var others = new List<RouteEndpointTransfer.EndpointIdentity>
            {
                new RouteEndpointTransfer.EndpointIdentity { Pid = 90564594u, LaunchGuid = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb" },
            };
            var transports = new List<RouteEndpointTransfer.VesselIdentity>
            {
                new RouteEndpointTransfer.VesselIdentity { Pid = 612987736u, LaunchGuid = "cccccccccccccccccccccccccccccccc" },
            };
            var snapshots = new List<RouteEndpointResolver.SurfaceVesselSnapshot>
            {
                Snap(612987736u, "cccccccccccccccccccccccccccccccc", 0u, 5.0),
                Snap(90564594u, "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb", 0u, 9.0),
            };
            bool ok = RouteEndpointResolver.TrySurfaceFallbackPure(
                new Vector3d(0, 0, 0), Body, snapshots, null, transports, others,
                RouteOrchestrator.SurfaceProximityRadiusMeters,
                out Vessel _, out uint _, out double _, out int transportsSkipped,
                out int otherSkipped, out uint _, out string reason);

            Assert.False(ok);
            Assert.Equal(1, transportsSkipped);
            Assert.Equal(1, otherSkipped);
            Assert.Equal("no-candidate-after-transport-exclusion", reason);
        }

        // catches: a guard that refuses the depot's respawn because another stop names a
        // DIFFERENT launch of the same craft file (same baked pid, guids differ): that stop's
        // vessel is not this candidate.
        [Fact]
        public void IsOtherRouteEndpoint_SamePidDifferentLaunch_IsNotTheOtherEndpoint()
        {
            var others = new List<RouteEndpointTransfer.EndpointIdentity>
            {
                new RouteEndpointTransfer.EndpointIdentity
                {
                    Pid = DestinationPid, RootPartUId = DestinationRootPartUId, LaunchGuid = DestinationGuid,
                },
            };

            Assert.False(RouteEndpointTransfer.IsOtherRouteEndpoint(
                RoverPid, RoverGuid, RoverRootPartUId, others, out string miss));
            Assert.Equal(string.Empty, miss);
            // The root part flightID is launch-unique: a match there is the vessel.
            Assert.True(RouteEndpointTransfer.IsOtherRouteEndpoint(
                1u, null, DestinationRootPartUId, others, out string byRoot));
            Assert.Equal("route-other-endpoint", byRoot);
            // Same pid, guid unknown on the candidate: no evidence it differs.
            Assert.True(RouteEndpointTransfer.IsOtherRouteEndpoint(
                DestinationPid, null, 0u, others, out _));
        }

        // catches: a route whose silo came back under a new identity (the end keeps the recorded one)
        // and whose depot is gone for good taking the silo as its depot too: it would load from and
        // deliver into one craft. The link row the respawn writes says the two are one ship.
        [Fact]
        public void IsOtherRouteEndpoint_TheOtherEndsShipBackUnderANewIdentity_IsTheOtherEndpoint()
        {
            const string returnedGuid = "5d1c3c0b00000000000000000000bbbb";
            var others = new List<RouteEndpointTransfer.EndpointIdentity>
            {
                new RouteEndpointTransfer.EndpointIdentity
                {
                    Pid = DestinationPid, RootPartUId = DestinationRootPartUId, LaunchGuid = DestinationGuid,
                },
            };
            Assert.False(RouteEndpointTransfer.IsOtherRouteEndpoint(77u, returnedGuid, 78u, others, out _));

            Assert.True(VesselNameStore.AddLink(
                returnedGuid, DestinationGuid, VesselIdentityLinkKind.Spawn, "test"));
            Assert.True(RouteEndpointTransfer.IsOtherRouteEndpoint(77u, returnedGuid, 78u, others, out string reason));
            Assert.Equal("route-other-endpoint", reason);
            // Mirror: a relaunch of the same craft file, which no row joins, is another ship.
            Assert.False(RouteEndpointTransfer.IsOtherRouteEndpoint(
                RoverPid, RoverGuid, RoverRootPartUId, others, out _));
        }

        // catches: the guard reading the owners themselves, an identity-less KSC origin, or a
        // second endpoint recorded on the SAME vessel as a conflict.
        [Fact]
        public void CollectOtherEndpoints_SkipsOwnersKscOriginAndTheSameRecordedVessel()
        {
            RouteEndpoint stopEndpoint = DestinationEndpoint();
            RouteEndpoint sameVesselOtherPort = stopEndpoint;
            sameVesselOtherPort.Latitude += 0.0001;
            RouteEndpoint pickup = PickupDepotEndpoint();

            Route kscRoute = new RouteFixtureBuilder()
                .WithId("route-ksc")
                .WithKscOrigin(true)
                .WithStop(Stop(pickup, pickup: true))
                .WithStop(Stop(stopEndpoint, pickup: false))
                .WithStop(Stop(sameVesselOtherPort, pickup: false))
                .Build();

            List<RouteEndpointTransfer.EndpointIdentity> others =
                RouteEndpointTransfer.CollectOtherEndpointIdentities(
                    RouteEndpointTransfer.FindOwners(new List<Route> { kscRoute }, stopEndpoint), stopEndpoint);

            Assert.Single(others);
            Assert.Equal(DepotAtDockPid, others[0].Pid);
            Assert.Equal(DepotRootPartUId, others[0].RootPartUId);
        }

        // catches: the refusal going silent. A guard that keeps an endpoint lost must say why,
        // naming the vessel it refused.
        [Fact]
        public void FormatOtherEndpointRefusal_NamesTheRefusedVessel()
        {
            string line = RouteEndpointResolver.FormatOtherEndpointRefusal(
                DestinationEndpoint(), 1, RoverPid, false, 0u);
            Assert.Equal(
                "Endpoint proximity other-endpoint excluded: skipped=1 pid=2326610345 "
                + "reason=route-other-endpoint endpointPid=2326610345 body=Kerbin - a vessel "
                + "another endpoint of this route is bound to is never a substitute; the "
                + "endpoint stays lost",
                line);
        }

        // catches: a same-pid transfer reading `from=X to=X`. The guids close the line.
        [Fact]
        public void FormatTransferLine_SamePidDifferentLaunch_NamesBothGuids()
        {
            string line = RouteEndpointTransfer.FormatTransferLine(
                "7a824b4a-0000", RouteEndpointTransfer.EndpointRole.Destination, 0,
                DestinationPid, "Fuel Rover 1", RoverPid, "Fuel Rover 1",
                RouteEndpointResolver.EndpointResolutionStep.SurfaceProximity,
                48.0, true, Body, 44468999.5, DestinationGuid, RoverGuid);

            Assert.EndsWith(
                "at ut=44468999.5 fromGuid=107d52c6b2404d649994943461662d22 "
                + "toGuid=07f6609b8a494afda21a27ebfff38203",
                line);
        }
    }
}
