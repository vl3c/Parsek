using System.Collections.Generic;
using System.Linq;
using Parsek.Logistics;
using Xunit;
using D = Parsek.Tests.StationMeetingDiagnosticTests;

namespace Parsek.Tests
{
    // The origin half of the supply route station hold (owner ruling 2026-12-12, "Pause it too"):
    // a route that starts docked at an orbital station (a Stop start or a mid-tree docked origin)
    // pauses while that station is off the orbit it was on at the recorded undock, with the stop
    // hold's messages, and resumes by itself when it is back. The reading comes from the backing
    // mission's loop-unit build (StationOriginLock, Missions); Logistics only reads it.
    public partial class StationLoopCancelTests
    {
        private const uint OriginPid = 777;
        private const string OriginGuid = "eeee5555ffff6666aaaa7777bbbb8888";
        private const string OriginName = "Depot Beta";
        private const double OriginUndockUT = 150.0;

        private static OrbitSegment OriginElements()
        {
            OrbitSegment e = D.StationElements(mEp: 2.0);
            e.semiMajorAxis = 720000.0;
            return e;
        }

        private static StationLiveOrbit OriginLive(OrbitSegment e)
        {
            StationLiveOrbit live = D.LiveStation(e, OriginGuid);
            live.VesselName = OriginName;
            return live;
        }

        private static StationLiveOrbit OriginMatch() => OriginLive(OriginElements());

        private static StationLiveOrbit OriginMoved()
        {
            OrbitSegment e = OriginElements();
            e.semiMajorAxis += 20000.0;
            return OriginLive(e);
        }

        private static StationLiveOrbit OriginFor(string kind)
        {
            switch (kind)
            {
                case "Moved": return OriginMoved();
                case "Gone": return default(StationLiveOrbit);
                case "NotAnOrbit":
                {
                    StationLiveOrbit live = OriginMatch();
                    live.OnSurface = true;
                    return live;
                }
                case "OtherBody":
                {
                    OrbitSegment e = OriginElements();
                    e.bodyName = "Mun";
                    return OriginLive(e);
                }
                default: throw new System.ArgumentException(kind);
            }
        }

        // The live side with two stations: the origin depot (OriginPid) and the destination
        // station (D.StationPid).
        private sealed class TwoStations : IBodyInfo, IStationGeometrySource
        {
            private readonly D.StationBodies inner = new D.StationBodies();
            public StationLiveOrbit Origin;
            public StationLiveOrbit Destination;

            public double RotationPeriod(string b) => inner.RotationPeriod(b);
            public double OrbitPeriod(string b) => inner.OrbitPeriod(b);
            public string ReferenceBodyName(string b) => inner.ReferenceBodyName(b);
            public double SoiRadius(string b) => inner.SoiRadius(b);
            public double OrbitalVelocity(string b) => inner.OrbitalVelocity(b);
            public double GravParameter(string b) => inner.GravParameter(b);
            public double Radius(string b) => inner.Radius(b);
            public bool TryGetVesselOrbit(uint pid, string g, out double p, out string body)
                => inner.TryGetVesselOrbit(pid, g, out p, out body);
            public TrajectoryMath.BoundaryFrame.BodyRotation? BodyRotationOf(string bodyName)
                => inner.BodyRotationOf(bodyName);

            public StationLiveOrbit ReadStationOrbit(uint vesselPid, string recordedGuid)
            {
                if (vesselPid == OriginPid) return Origin;
                if (vesselPid == D.StationPid) return Destination;
                return default(StationLiveOrbit);
            }
        }

        private sealed class OriginFixture
        {
            public RecordingTree Tree;
            public List<Recording> Committed;
            public TwoStations Source;
        }

        // A shuttle that starts docked at depot "s" (the docked stack, 100..150, coasting on the
        // depot's orbit), undocks at 150 (children: the transport "a" and the depot piece "o"),
        // and docks at 200 with the destination station (merged child "b", the station's pid).
        private static OriginFixture OriginTree(StationLiveOrbit origin, StationLiveOrbit destination)
        {
            OrbitSegment depot = OriginElements();
            OrbitSegment station = D.StationElements();
            Recording s = D.Leg("s", OriginPid, 100.0, OriginUndockUT, OriginGuid);
            s.TrackSections.Add(new TrackSection
            {
                referenceFrame = ReferenceFrame.Absolute,
                environment = SegmentEnvironment.ExoBallistic,
                startUT = 140.0,
                endUT = OriginUndockUT,
                frames = new List<TrajectoryPoint> { D.OnStation(depot, 140.0), D.OnStation(depot, OriginUndockUT) },
            });
            Recording a = D.Leg("a", D.ChaserPid, OriginUndockUT, D.DockUT);
            a.TrackSections.Add(new TrackSection
            {
                referenceFrame = ReferenceFrame.Absolute,
                environment = SegmentEnvironment.ExoBallistic,
                startUT = 190.0,
                endUT = D.DockUT,
                frames = new List<TrajectoryPoint> { D.OnStation(station, 190.0), D.OnStation(station, D.DockUT) },
            });
            Recording o = D.Leg("o", OriginPid, OriginUndockUT, 300.0, OriginGuid);
            Recording b = D.Leg("b", D.StationPid, D.DockUT, 300.0, D.StationGuid);
            var tree = new RecordingTree { Id = "t1", RootRecordingId = "s" };
            tree.Recordings["s"] = s;
            tree.Recordings["a"] = a;
            tree.Recordings["o"] = o;
            tree.Recordings["b"] = b;
            tree.BranchPoints.Add(new BranchPoint
            {
                Id = "u1",
                Type = BranchPointType.Undock,
                UT = OriginUndockUT,
                ParentRecordingIds = new List<string> { "s" },
                ChildRecordingIds = new List<string> { "a", "o" },
            });
            tree.BranchPoints.Add(D.Dock("bp1", "a", "b", D.DockUT, D.StationPid));
            // As recorded: the trip reader follows these, and cannot tell a depot the flight started
            // docked to from an own ship, so the route's own stations time it.
            s.ChildBranchPointId = a.ParentBranchPointId = o.ParentBranchPointId = "u1";
            a.ChildBranchPointId = b.ParentBranchPointId = "bp1";
            return new OriginFixture
            {
                Tree = tree,
                Committed = new List<Recording> { s, a, o, b },
                Source = new TwoStations { Origin = origin, Destination = destination },
            };
        }

        // A mid-tree docked-origin loop route from the depot to the fixture's station.
        private static Route OriginRoute(string id = "route-origin")
        {
            Route route = StationRoute(id);
            route.Name = "Depot Run";
            route.Origin = new RouteEndpoint { VesselPersistentId = OriginPid, LaunchGuid = OriginGuid };
            route.RecordedOriginUndockUT = OriginUndockUT;
            return route;
        }

        // The route's backing mission over the fixture's tree. The destination is left out: the
        // route's stop has no dock of the tree's, so the lock reads the one dock drawn.
        private static Mission OriginBackingMission(Route route)
        {
            Mission m = LoopMission(RouteBackingMission.MissionIdFor(route));
            m.KnownTrip = RouteBackingMission.KnownTripFor(route, true, default, null);
            return m;
        }

        private static GhostPlaybackLogic.LoopUnitSet BuildOrigin(OriginFixture f, Route route)
            => MissionLoopUnitBuilder.Build(
                new List<Mission> { OriginBackingMission(route) }, new[] { f.Tree }, f.Committed, 30.0, f.Source);

        private static string Eligibility(Route route)
            => RouteDispatchEvaluator.CheckEligibility(route, 1150.0, new EligibleEnv()).Reason;

        // --- Which routes have an origin station ---

        // catches: the origin hold reaching a route that does not start at an orbital station
        // (a Space Center launch, a harvest, a surface base, a launch-rooted route), or the
        // backing mission not naming the station of a route that does.
        [Fact]
        public void OriginStation_OnlyARouteStartingDockedAtAnOrbitalStation()
        {
            Route route = OriginRoute();
            Assert.True(RouteBackingMission.HasOrbitalOriginStation(route));
            Mission m = RouteBackingMission.BuildMission(route, 1000.0);
            StationLockFocus start = m.KnownTrip.StartFocus;
            Assert.Equal(OriginPid, start.StationPid);
            Assert.Equal(OriginGuid, start.StationGuid);
            Assert.Equal(OriginUndockUT, start.DockUT);

            Route ksc = OriginRoute(); ksc.IsKscOrigin = true;
            Route harvest = OriginRoute(); harvest.IsHarvestOrigin = true;
            Route surface = OriginRoute(); surface.Origin.IsSurface = true;
            Route launchRooted = OriginRoute(); launchRooted.RecordedOriginUndockUT = -1.0;
            Route noPid = OriginRoute(); noPid.Origin.VesselPersistentId = 0;
            foreach (Route r in new[] { ksc, harvest, surface, launchRooted, noPid })
            {
                Assert.False(RouteBackingMission.HasOrbitalOriginStation(r));
                Assert.False(RouteBackingMission.BuildMission(r, 1000.0).KnownTrip?.StartFocus.IsSet ?? false);
            }
            // A player mission never reads an origin station, whatever it carries.
            Mission player = LoopMission("m1");
            player.KnownTrip = m.KnownTrip;
            Assert.Null(TripTiming.Deciding(player, m.KnownTrip));
        }

        // --- The hold ---

        // catches: an origin station off the orbit it was on at the undock not reaching the route
        // as EndpointLost, the detail missing the origin spelling or its class, the backing
        // mission's unit being cancelled, or a screen message from the build.
        [Theory]
        [MemberData(nameof(NonMatchingStations))]
        public void OriginOffOrbit_EndpointLostWithTheOriginToken(string kind)
        {
            Route route = OriginRoute();
            OriginFixture f = OriginTree(OriginFor(kind), MatchStation());
            Assert.Equal(1, BuildOrigin(f, route).Count);
            Assert.Empty(screenMessages);

            Assert.True(StationLoopCancel.TryGetRouteBackingOriginReading(
                RouteBackingMission.MissionIdFor(route), out StationLoopReading reading));
            Assert.True(reading.NotMatched);
            Assert.Equal(OriginPid, reading.StationPid);
            Assert.True(RouteStationOrbitGate.TryGetOriginBlock(route, RouteBackingMission.MissionIdFor(route), out _));
            RouteDispatchEvaluator.EligibilityResult result =
                RouteDispatchEvaluator.CheckEligibility(route, 1150.0, new EligibleEnv());
            Assert.False(result.Eligible);
            Assert.Equal(EndpointLost, result.Kind);
            Assert.Equal("origin-endpoint-station-off-orbit:" + kind, result.Reason);
            Assert.Contains(logLines, l => l.Contains("Station route origin reading seeded") && l.Contains("notMatched=true")
                && l.Contains(" lock=NotMatched -> the route holds"));
        }

        // catches: an origin station on its recorded orbit read as off it (a matched depot must
        // dispatch exactly as before), or a route that stays held after the depot is back.
        [Fact]
        public void OriginBackOnOrbit_Resumes()
        {
            Route route = OriginRoute();
            OriginFixture f = OriginTree(OriginMatch(), MatchStation());
            BuildOrigin(f, route);
            Assert.True(StationLoopCancel.TryGetRouteBackingOriginReading(
                RouteBackingMission.MissionIdFor(route), out StationLoopReading matched));
            Assert.False(matched.NotMatched);
            Assert.True(RouteDispatchEvaluator.CheckEligibility(route, 1150.0, new EligibleEnv()).Eligible);

            f.Source.Origin = OriginMoved();
            BuildOrigin(f, route);
            Assert.Equal("origin-endpoint-station-off-orbit:Moved", Eligibility(route));
            Assert.Contains(logLines, l => l.Contains("Station route origin reading changed") && l.Contains("notMatched=true"));

            f.Source.Origin = OriginMatch();
            BuildOrigin(f, route);
            Assert.False(RouteStationOrbitGate.TryGetOriginBlock(route, RouteBackingMission.MissionIdFor(route), out _));
            Assert.True(RouteDispatchEvaluator.CheckEligibility(route, 1150.0, new EligibleEnv()).Eligible);
        }

        // catches: a route whose origin is not a station being held by an origin reading (its
        // backing mission reads none; a reading under its id must not hold it either), or the
        // stop hold changing for such a route.
        [Fact]
        public void NonStationOrigin_Unaffected()
        {
            // A launch-rooted route over the same flight: no origin reading is made, the stop
            // hold works as before.
            Route plain = StationRoute();
            OriginFixture f = OriginTree(OriginMoved(), MovedStation());
            MissionLoopUnitBuilder.Build(new List<Mission> { LoopMission(RouteBackingMission.MissionIdFor(plain)) },
                new[] { f.Tree }, f.Committed, 30.0, f.Source);
            Assert.False(StationLoopCancel.TryGetRouteBackingOriginReading(
                RouteBackingMission.MissionIdFor(plain), out _));
            Assert.Equal("stop-0-endpoint-station-off-orbit:Moved", Eligibility(plain));

            // A held origin reading under the route's id does not reach a non-station origin.
            Route held = OriginRoute("route-held");
            BuildOrigin(OriginTree(OriginMoved(), MatchStation()), held);
            Assert.Equal("origin-endpoint-station-off-orbit:Moved", Eligibility(held));
            held.IsKscOrigin = true;
            Assert.False(RouteStationOrbitGate.TryGetOriginBlock(held, RouteBackingMission.MissionIdFor(held), out _));
            Assert.True(RouteDispatchEvaluator.CheckEligibility(held, 1150.0, new EligibleEnv()).Eligible);
            held.IsKscOrigin = false;
            held.Origin.VesselPersistentId = OriginPid + 1;
            held.Origin.LaunchGuid = null;
            Assert.False(RouteStationOrbitGate.TryGetOriginBlock(held, RouteBackingMission.MissionIdFor(held), out _));
            held.Origin.VesselPersistentId = OriginPid;
            held.Origin.LaunchGuid = "0123456789abcdef0123456789abcdef";
            Assert.False(RouteStationOrbitGate.TryGetOriginBlock(held, RouteBackingMission.MissionIdFor(held), out _));
            held.Origin.LaunchGuid = OriginGuid;
            held.Origin.IsSurface = true;
            Assert.False(RouteStationOrbitGate.TryGetOriginBlock(held, RouteBackingMission.MissionIdFor(held), out _));
            held.Origin.IsSurface = false;
            held.IsHarvestOrigin = true;
            Assert.False(RouteStationOrbitGate.TryGetOriginBlock(held, RouteBackingMission.MissionIdFor(held), out _));
            held.IsHarvestOrigin = false;
            Assert.True(RouteStationOrbitGate.TryGetOriginBlock(held, RouteBackingMission.MissionIdFor(held), out _));
            held.BackingMissionTreeId = null;
            Assert.False(RouteStationOrbitGate.TryGetOriginBlock(held, RouteBackingMission.MissionIdFor(held), out _));
        }

        // catches (the ruling's case): an orbital start depot plus an orbital destination never
        // held for the depot (the destination's lock alone was read), or the destination's hold
        // winning over the origin's; and the destination still holding when only it moved.
        [Fact]
        public void OriginAndDestinationBothOrbital_HeldByTheOrigin()
        {
            Route both = OriginRoute("route-both");
            BuildOrigin(OriginTree(OriginMoved(), MovedStation()), both);
            Assert.True(StationLoopCancel.TryGetRouteBackingReading(RouteBackingMission.MissionIdFor(both), out StationLoopReading dest));
            Assert.True(dest.NotMatched);
            Assert.Equal("origin-endpoint-station-off-orbit:Moved", Eligibility(both));
            Assert.True(RouteStationOrbitGate.TryGetHold(both, out string detail, out int stop, out StationLoopReading reading));
            Assert.Equal("origin-endpoint-station-off-orbit:Moved", detail);
            Assert.Equal(-1, stop);
            Assert.Equal(OriginName, reading.StationName);

            Route originOnly = OriginRoute("route-origin-only");
            BuildOrigin(OriginTree(OriginMoved(), MatchStation()), originOnly);
            Assert.Equal("origin-endpoint-station-off-orbit:Moved", Eligibility(originOnly));

            Route destOnly = OriginRoute("route-dest-only");
            BuildOrigin(OriginTree(OriginMatch(), MovedStation()), destOnly);
            Assert.Equal("stop-0-endpoint-station-off-orbit:Moved", Eligibility(destOnly));
        }

        // catches: a held route still drawing its ghost while its depot is off its orbit.
        [Fact]
        public void GhostSelector_HidesTheRouteWhileTheOriginIsOffOrbit()
        {
            Route route = OriginRoute();
            RouteStore.AddRoute(route);
            OriginFixture f = OriginTree(OriginMoved(), MatchStation());
            BuildOrigin(f, route);
            Assert.Empty(RouteGhostDriverSelector.SelectGhostDrivingBackingMissions(
                RouteStore.CommittedRoutes, 1100.0));

            f.Source.Origin = OriginMatch();
            BuildOrigin(f, route);
            Assert.Single(RouteGhostDriverSelector.SelectGhostDrivingBackingMissions(
                RouteStore.CommittedRoutes, 1100.0));
        }

        // catches: the origin station's class change not moving the loop-unit signature (the
        // route tick's cached unit would never read the depot again), or a route without an
        // origin station gaining the origin token.
        [Fact]
        public void Signature_FoldsTheOriginStation()
        {
            // On rails: a loaded station's token is re-classified only every few calls
            // (StationLockMemo.IsLoadedReadingFresh), an on-rails one on any element change.
            StationLiveOrbit onRails = OriginMatch();
            onRails.Packed = true;
            StationLiveOrbit movedOnRails = OriginMoved();
            movedOnRails.Packed = true;
            Route route = OriginRoute();
            OriginFixture f = OriginTree(onRails, MatchStation());
            var missions = new List<Mission> { OriginBackingMission(route) };
            MissionLoopUnitBuilder.Build(missions, new[] { f.Tree }, f.Committed, 30.0, f.Source);
            string matched = MissionLoopUnitBuilder.BuildSignature(missions, new[] { f.Tree }, f.Committed, 30.0, f.Source);
            Assert.Contains("SO:" + OriginPid + "=Match", matched);
            f.Source.Origin = movedOnRails;
            string moved = MissionLoopUnitBuilder.BuildSignature(missions, new[] { f.Tree }, f.Committed, 30.0, f.Source);
            Assert.NotEqual(matched, moved);
            Assert.Contains("SO:" + OriginPid + "=Moved", moved);

            var plain = new List<Mission> { LoopMission(RouteBackingMission.MissionIdFor(StationRoute())) };
            Assert.Contains("SO:-@", MissionLoopUnitBuilder.BuildSignature(
                plain, new[] { f.Tree }, f.Committed, 30.0, f.Source));
        }

        // --- The reading ---

        // catches: the undock picker taking an undock that is not the route's (more than a second
        // away), or a missing undock holding the route (no meeting point: never held).
        [Fact]
        public void Read_FindsTheRecordedUndock_ElseNoMeetingPointAndNotHeld()
        {
            OriginFixture f = OriginTree(OriginMoved(), MatchStation());
            Assert.NotNull(StationOriginLock.FindOriginUndock(f.Tree, OriginUndockUT + 0.5));
            Assert.Null(StationOriginLock.FindOriginUndock(f.Tree, OriginUndockUT + 1.5));
            Assert.Null(StationOriginLock.FindOriginUndock(f.Tree, double.NaN));

            Route route = OriginRoute();
            Mission m = OriginBackingMission(route);
            StationLockResult read = StationOriginLock.Read(m.KnownTrip, f.Tree, null, f.Source);
            Assert.Equal(StationLockState.NotMatched, read.State);
            Assert.Equal(StationMeetingOrigin.OriginUndock, read.Candidate.Origin);
            Assert.Equal("u1", read.Candidate.BranchPointId);
            Assert.True(read.HaveMeeting);
            Assert.Equal(OriginName, read.StationName);

            Assert.Equal(StationLockState.NotEvaluated, StationOriginLock.Read(m.KnownTrip, f.Tree, null, null).State);

            m.KnownTrip.StartUndockUT = OriginUndockUT + 5.0;
            StationLockResult none = StationOriginLock.Read(m.KnownTrip, f.Tree, null, f.Source);
            Assert.Equal(StationLockState.NoMeetingPoint, none.State);
            Assert.False(none.LiveRead);
            StationLoopCancel.ObserveRouteBackingOrigin(m, none, f.Committed);
            Assert.True(StationLoopCancel.TryGetRouteBackingOriginReading(m.Id, out StationLoopReading r));
            Assert.False(r.NotMatched);
            Assert.False(RouteStationOrbitGate.TryGetOriginBlock(route, m.Id, out _));
        }

        // catches: the origin reading surviving a load.
        [Fact]
        public void OriginReading_ResetForLoad_DropsIt()
        {
            Route route = OriginRoute();
            BuildOrigin(OriginTree(OriginMoved(), MatchStation()), route);
            Assert.True(RouteStationOrbitGate.TryGetOriginBlock(route, RouteBackingMission.MissionIdFor(route), out _));
            StationLoopCancel.ResetForLoad();
            Assert.False(StationLoopCancel.TryGetRouteBackingOriginReading(RouteBackingMission.MissionIdFor(route), out _));
            Assert.False(RouteStationOrbitGate.TryGetOriginBlock(route, RouteBackingMission.MissionIdFor(route), out _));
        }

        // --- Token, text and messages ---

        // catches: the origin token drifting from the spelling the presentation and the history
        // key on, a speed flag on a class other than Moved, or a stop detail read as the origin.
        [Fact]
        public void OriginToken_Spelling()
        {
            Assert.Equal("origin-endpoint-station-off-orbit:Moved", RouteStationOrbitGate.FormatOriginDetail(StationOrbitClass.Moved));
            Assert.Equal("origin-endpoint-station-off-orbit:Moved:speed",
                RouteStationOrbitGate.FormatOriginDetail(StationOrbitClass.Moved, true));
            Assert.Equal("origin-endpoint-station-off-orbit:Gone",
                RouteStationOrbitGate.FormatOriginDetail(StationOrbitClass.Gone, true));
            string detail = RouteStationOrbitGate.FormatOriginDetail(StationOrbitClass.Moved, true);
            Assert.True(RouteStationOrbitGate.IsStationOffOrbitHold(detail));
            Assert.True(RouteStationOrbitGate.IsOriginStationHold(detail));
            Assert.True(RouteStationOrbitGate.TryParseStationCause(detail, out StationOrbitClass cls, out bool bySpeed));
            Assert.Equal(StationOrbitClass.Moved, cls);
            Assert.True(bySpeed);
            Assert.False(RouteStationOrbitGate.IsOriginStationHold("stop-0-endpoint-station-off-orbit:Moved"));
            Assert.False(RouteStationOrbitGate.IsOriginStationHold("origin-pid-miss"));
            Assert.False(RouteStationOrbitGate.IsOriginStationHold(null));
        }

        // catches: the origin hold reading as the destination's text, or as the generic "origin
        // vessel not found" (which says to look for another vessel), and the Route History row
        // keeping the live-route advice.
        [Theory]
        [InlineData("origin-endpoint-station-off-orbit:Moved", "OriginStationMovedOffOrbit", "CompactOriginStationMoved")]
        [InlineData("origin-endpoint-station-off-orbit:Moved:speed", "OriginStationAtDifferentSpeed", "CompactOriginStationAtDifferentSpeed")]
        [InlineData("origin-endpoint-station-off-orbit:OtherBody", "OriginStationOrbitsOtherBody", "CompactOriginStationOrbitsOtherBody")]
        [InlineData("origin-endpoint-station-off-orbit:NotAnOrbit", "OriginStationNotInStableOrbit", "CompactOriginStationNotInStableOrbit")]
        [InlineData("origin-endpoint-station-off-orbit:Gone", "OriginStationGone", "CompactOriginStationGone")]
        [InlineData("origin-endpoint-station-off-orbit:Drifted", "OriginStationOffOrbit", "CompactOriginStationOffOrbit")]
        public void OriginHoldText_NamesWhatChangedAboutTheDepot(string detail, string longName, string compactName)
        {
            string Clause(string name) => LogisticsHoldClauses.All.Single(c => c.Name == name).Format;
            Assert.Equal(Clause(longName), LogisticsHoldPresentation.DescribeHold(EndpointLost, detail, 0.0));
            Assert.Equal(Clause(compactName), LogisticsHoldPresentation.CompactHold(EndpointLost, detail, 0.0));
            string history = LogisticsHoldPresentation.DescribeHoldForHistory(EndpointLost, detail, 0.0, null);
            Assert.DoesNotContain(" - ", history);
            Assert.StartsWith("origin station ", history);
            Assert.DoesNotContain("could not be found", LogisticsHoldPresentation.DescribeHold(EndpointLost, detail, 0.0));
        }

        // catches: no message when a route stops delivering because its depot moved, a message
        // per tick, a resumed message naming the wrong station (the destination, which never
        // held), or a message on the seed.
        [Fact]
        public void OriginHold_OneMessageIntoAndOutOfTheHold()
        {
            Route route = OriginRoute();
            RouteStore.AddRoute(route);
            InstallLoopSeams();
            var env = new EligibleEnv();
            OriginFixture f = OriginTree(OriginMatch(), MatchStation());
            BuildOrigin(f, route);

            RouteOrchestrator.Tick(1100.0, env);           // seeds: running, no message
            Assert.Empty(RouteHoldMessages());

            f.Source.Origin = OriginMoved();
            BuildOrigin(f, route);
            RouteOrchestrator.Tick(1101.0, env);
            RouteOrchestrator.Tick(1102.0, env);
            Assert.Equal(new[]
            {
                "Supply route Depot Run paused: Depot Beta was moved off the orbit the route was"
                    + " recorded to (20.0 km off, the ship can follow it up to 6.8 km). Put it back to resume deliveries.",
            }, RouteHoldMessages());

            clock += StationLoopCancel.MinMessageSpacingSeconds;
            f.Source.Origin = OriginMatch();
            BuildOrigin(f, route);
            RouteOrchestrator.Tick(1103.0, env);
            RouteOrchestrator.Tick(1104.0, env);
            Assert.Equal(2, RouteHoldMessages().Count);
            Assert.Equal("Supply route Depot Run resumed: Depot Beta is back on its recorded orbit.",
                RouteHoldMessages()[1]);
        }

        // catches: a held origin crossing still dispatching, debiting or delivering.
        [Fact]
        public void OriginHold_LoopCrossing_IsAHeldRun()
        {
            Route route = OriginRoute();
            RouteStore.AddRoute(route);
            InstallLoopSeams();
            BuildOrigin(OriginTree(OriginMoved(), MatchStation()), route);

            RouteOrchestrator.Tick(1150.0, new EligibleEnv());

            Assert.Equal(0, originDebits);
            Assert.Equal(0, deliveries);
            List<RouteEvent> held = RowsOf(route, RouteEventType.RouteHeld);
            Assert.Single(held);
            Assert.Equal("origin-endpoint-station-off-orbit:Moved", held[0].RouteEndpointReason);
            Assert.Empty(RowsOf(route, RouteEventType.RouteEndpointLost));
            Assert.Equal(RouteStatus.Active, route.Status);
        }

        // catches: an origin-station route held for its DESTINATION posting "resumed" when the
        // backing flight stops meeting the destination (the destination reading is dropped): the
        // origin reading is always there once built, so the old "both readings gone" test never
        // forgot such a hold (review of the origin hold, 2026-12-13). The contract of
        // RouteHold_ReadingDropped_ForgetsWithoutAResumedMessage holds for this route too.
        [Fact]
        public void OriginRoute_HeldForDestination_DestinationReadingDropped_ForgetsWithoutAResumedMessage()
        {
            Route route = OriginRoute("route-dest-dropped");
            RouteStore.AddRoute(route);
            string mid = RouteBackingMission.MissionIdFor(route);
            BuildOrigin(OriginTree(OriginMatch(), MovedStation()), route);
            Assert.True(StationLoopCancel.TryGetRouteBackingReading(mid, out StationLoopReading dest));
            Assert.True(dest.NotMatched);
            RouteStationOrbitGate.ObserveHold(route, mid);
            Assert.Contains(logLines, l => l.Contains("Station route hold seeded") && l.Contains("held=true"));
            Assert.True(StationLoopCancel.TryGetRouteHoldKind(route.Id, out bool heldForOrigin, out _, out _));
            Assert.False(heldForOrigin);

            OriginFixture f = OriginTree(OriginMatch(), MovedStation());
            f.Tree.BranchPoints.RemoveAll(bp => bp.Id == "bp1");
            BuildOrigin(f, route);
            Assert.False(StationLoopCancel.TryGetRouteBackingReading(mid, out _));
            Assert.True(StationLoopCancel.TryGetRouteBackingOriginReading(mid, out _));

            clock += StationLoopCancel.MinMessageSpacingSeconds;
            RouteStationOrbitGate.ObserveHold(route, mid);
            Assert.Empty(RouteHoldMessages());
            Assert.Contains(logLines, l => l.Contains("Station route hold memory dropped") && l.Contains(route.Id));
        }

        // catches: a route held for its start depot and then re-trimmed to the Default start (no
        // recorded origin undock) posting "resumed: <depot> is back" from the stale origin
        // reading, and that reading outliving the origin until the next load.
        [Fact]
        public void OriginHeld_RouteNoLongerStartsAtTheStation_ForgetsWithoutAResumedMessage()
        {
            Route route = OriginRoute("route-retrimmed");
            RouteStore.AddRoute(route);
            string mid = RouteBackingMission.MissionIdFor(route);
            BuildOrigin(OriginTree(OriginMoved(), MatchStation()), route);
            RouteStationOrbitGate.ObserveHold(route, mid);
            Assert.True(StationLoopCancel.TryGetRouteHoldKind(route.Id, out bool heldForOrigin, out _, out _));
            Assert.True(heldForOrigin);

            // RouteTrimService.CopyDefinition carries the Default start's -1.
            route.RecordedOriginUndockUT = -1.0;
            Assert.False(RouteBackingMission.HasOrbitalOriginStation(route));
            OriginFixture f = OriginTree(OriginMoved(), MatchStation());
            MissionLoopUnitBuilder.Build(new List<Mission> { RouteBackingMission.BuildMission(route, 1000.0) },
                new[] { f.Tree }, f.Committed, 30.0, f.Source);
            Assert.False(StationLoopCancel.TryGetRouteBackingOriginReading(mid, out _));
            Assert.Contains(logLines, l => l.Contains("Station route origin reading")
                && l.Contains("no longer starts at an orbital station; reading dropped"));

            clock += StationLoopCancel.MinMessageSpacingSeconds;
            RouteStationOrbitGate.ObserveHold(route, mid);
            Assert.Empty(RouteHoldMessages());
            Assert.Contains(logLines, l => l.Contains("Station route hold memory dropped") && l.Contains(route.Id));
        }

        // catches: the silent forget swallowing a real release: a route held for its depot whose
        // depot comes back still says "resumed", even when its destination reading is gone.
        [Fact]
        public void OriginHeld_DepotBack_DestinationReadingGone_StillResumes()
        {
            Route route = OriginRoute("route-depot-back");
            RouteStore.AddRoute(route);
            string mid = RouteBackingMission.MissionIdFor(route);
            BuildOrigin(OriginTree(OriginMoved(), MatchStation()), route);
            RouteStationOrbitGate.ObserveHold(route, mid);

            OriginFixture f = OriginTree(OriginMatch(), MatchStation());
            f.Tree.BranchPoints.RemoveAll(bp => bp.Id == "bp1");
            BuildOrigin(f, route);
            Assert.False(StationLoopCancel.TryGetRouteBackingReading(mid, out _));

            clock += StationLoopCancel.MinMessageSpacingSeconds;
            RouteStationOrbitGate.ObserveHold(route, mid);
            Assert.Equal(new[] { "Supply route Depot Run resumed: Depot Beta is back on its recorded orbit." },
                RouteHoldMessages());
        }
    }
}
