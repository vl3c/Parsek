using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// What a rival's flight left behind (multiplayer R3W-11, R3W-12): <see cref="RivalLeftover"/>, how the
    /// flight carries it, when its files are opened and where it stands.
    /// </summary>
    [Collection("Sequential")]
    public class RivalLeftoverTests : IDisposable
    {
        private const double Until = 9000.0;
        private const double KerbinSoi = 84159286.0;

        public RivalLeftoverTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static UnrecordedCoastBridge.BridgeBody? Bodies(string name)
        {
            UnrecordedCoastBridge.BridgeBody? body = RivalFlightFlattenTests.Body(name);
            if (!body.HasValue)
                return null;
            UnrecordedCoastBridge.BridgeBody known = body.Value;
            known.SphereOfInfluence = name == "Kerbin" ? KerbinSoi : 0.0;
            return known;
        }

        private static RivalFlightHeader Header(TerminalState? end) => new RivalFlightHeader
        {
            PlayerId = "ana", RecordingId = "rec1", VesselName = "Kerbal X", RecordingFormatVersion = 2,
            StartUT = 100, EndUT = 200, Playable = true, TerrainHeightAtEnd = double.NaN, TerminalStateValue = end,
        };

        private static RivalFlightHeader InOrbit(double sma = 700000, double ecc = 0.01, TerminalState? end = TerminalState.Orbiting)
        {
            RivalFlightHeader h = Header(end);
            h.TerminalOrbitBody = "Kerbin";
            h.TerminalOrbitSemiMajorAxis = sma;
            h.TerminalOrbitEccentricity = ecc;
            h.TerminalOrbitInclination = 5;
            h.TerminalOrbitMeanAnomalyAtEpoch = 0.2;
            h.TerminalOrbitEpoch = 190;
            return h;
        }

        private static RivalFlightHeader OnGround(double lat = 10, double lon = 20, string body = "Mun", TerminalState? end = TerminalState.Landed)
        {
            RivalFlightHeader h = Header(end);
            h.TerminalPosition = new SurfacePosition { body = body, latitude = lat, longitude = lon, altitude = 500 };
            return h;
        }

        private static string Add(ref RivalFlightHeader header, double? until = Until, string type = "Station", IReadOnlyList<RivalFlightHeader> mission = null)
        {
            bool added = RivalLeftover.TryAdd(ref header, new StandingLeftover
            {
                RecordingId = header.RecordingId, FromUT = header.EndUT, UntilUT = until, TypeName = type,
            }, Bodies, out string dropped, mission);
            Assert.Equal(added, dropped == null);
            Assert.Equal(added, header.LeftoverUntilUT.HasValue);
            return dropped;
        }

        private static RivalFlight Left(RivalFlightHeader header, double? until = Until)
        {
            Assert.Null(Add(ref header, until));
            return new RivalFlight(header);
        }

        private static TrajectoryPoint At(double ut, double lat, double lon, double alt = 500, string body = "Mun") => new TrajectoryPoint
        {
            ut = ut, latitude = lat, longitude = lon, altitude = alt, bodyName = body,
            rotation = new Quaternion(0f, 0f, 0f, 1f), recordedGroundClearance = double.NaN,
        };

        private static void Open(RivalFlight flight, List<OrbitSegment> segments, params TrajectoryPoint[] points)
        {
            Assert.True(flight.AttachPayload(new RivalFlightPayload { Points = points.ToList(), OrbitSegments = segments },
                Bodies, out string reason), reason);
        }

        // ------------------------------------------------------------------ what counts

        [Theory]
        [InlineData(null, "no-place")]
        [InlineData(TerminalState.Orbiting, null)]
        [InlineData(TerminalState.SubOrbital, null)]
        [InlineData(TerminalState.Landed, "no-place")]
        [InlineData(TerminalState.Destroyed, "ending")]
        [InlineData(TerminalState.Recovered, "ending")]
        [InlineData(TerminalState.Docked, "ending")]
        [InlineData(TerminalState.Boarded, "ending")]
        public void TheEndingDecides(TerminalState? end, string dropped)
        {
            RivalFlightHeader orbit = InOrbit(end: end);
            Assert.Equal(end.HasValue ? dropped : null, Add(ref orbit));
            RivalFlightHeader ground = OnGround(end: end);
            Assert.Equal(end == TerminalState.Landed || end == null ? null : dropped ?? "no-place", Add(ref ground));
            RivalFlightHeader nowhere = Header(end);
            Assert.Equal(dropped ?? "no-place", Add(ref nowhere));
        }

        [Fact]
        public void DebrisAndAFlightThatCannotBePlayed_LeaveNothing()
        {
            RivalFlightHeader debris = InOrbit(), broken = InOrbit();
            debris.IsDebris = true;
            broken.Playable = false;
            Assert.Equal("ending", Add(ref debris));
            Assert.Equal("ending", Add(ref broken));
        }

        [Fact]
        public void TheEnd_IsTheRowsOrFarAndFinite_AndNeverBeforeTheFlights()
        {
            RivalFlightHeader open = OnGround(), closed = OnGround(), over = OnGround(), endless = OnGround();
            Assert.Null(Add(ref open, null));
            Assert.Equal(RivalLeftover.OpenEndUT, open.LeftoverUntilUT);
            Assert.Null(Add(ref closed));
            Assert.Equal(Until, closed.LeftoverUntilUT);
            Assert.Equal("over", Add(ref over, 200));
            Assert.Null(Add(ref endless, 1e300));
            Assert.Equal(RivalLeftover.OpenEndUT, endless.LeftoverUntilUT);
        }

        [Theory]
        [InlineData("Station", VesselType.Station)]
        [InlineData("Lander", VesselType.Lander)]
        [InlineData("Flag", null)]
        [InlineData("EVA", null)]
        [InlineData("7", null)]
        [InlineData("99", null)]
        [InlineData("Ship, Station", null)]
        [InlineData("nonsense", null)]
        [InlineData(null, null)]
        public void TheType_IsACraftsOrNotKnown(string name, VesselType? type)
        {
            RivalFlightHeader header = InOrbit();
            Assert.Null(Add(ref header, type: name));
            Assert.Equal(type, header.LeftoverType);
            Assert.Equal(type ?? VesselType.Ship, RivalMapPresence.IconOf(new RivalFlight(header)));
        }

        // ------------------------------------------------------------------ the edge of a sphere of influence

        [Theory]
        [InlineData(60000000.0, 0.99, 0.2)]
        [InlineData(60000000.0, 0.99, -0.2)]
        [InlineData(60000000.0, 0.99, 6.4)]
        [InlineData(-5000000.0, 1.2, 0.3)]
        [InlineData(-5000000.0, 1.2, -3.0)]
        public void ACraftOnItsWayOut_GoesAtTheEdge(double sma, double ecc, double meanAnomaly)
        {
            RivalFlightHeader header = InOrbit(sma, ecc);
            header.TerminalOrbitMeanAnomalyAtEpoch = meanAnomaly;
            header.TerminalOrbitEpoch = header.EndUT;
            Assert.Null(Add(ref header, null));
            double ut = header.LeftoverUntilUT.Value;
            Assert.InRange(ut, header.EndUT + 1, 1e8);
            OrbitSegment orbit = RivalLeftover.OrbitOf(header, header.EndUT, ut);
            double mu = Bodies("Kerbin").Value.Rotation.GravParameter;
            double Radius(double at)
            {
                Assert.True(BallisticExtrapolator.TryPropagate(orbit, mu, at, out Vector3d position, out _));
                return position.magnitude;
            }
            Assert.InRange(Radius(ut), KerbinSoi - 100, KerbinSoi + 100);
            // The first time: inside all the way there.
            for (int i = 0; i < 200; i++)
                Assert.True(Radius(header.EndUT + (ut - header.EndUT) * i / 200.0) < KerbinSoi);
        }

        [Theory]
        [InlineData(60000000.0, 0.99, 3.1)]
        [InlineData(-5000000.0, 1.2, 900.0)]
        public void ACraftThatIsOutsideAlready_IsNotShown(double sma, double ecc, double meanAnomaly)
        {
            RivalFlightHeader header = InOrbit(sma, ecc);
            header.TerminalOrbitMeanAnomalyAtEpoch = meanAnomaly;
            header.TerminalOrbitEpoch = header.EndUT;
            Assert.Equal("over", Add(ref header, null));
        }

        // ------------------------------------------------------------------ launch areas

        [Theory]
        [InlineData("Kerbin", -0.0972, -74.5577, true)]      // the pad
        [InlineData("Kerbin", -0.0972, 285.4423, true)]      // the same, a turn further
        [InlineData("Kerbin", -0.0495, -74.6, true)]         // the middle of the runway
        [InlineData("Kerbin", -0.0972, -74.65, false)]       // among the buildings, a kilometre away
        [InlineData("Mun", -0.0972, -74.5577, false)]
        [InlineData("Kerbin", -6.5604, -143.95, true)]       // the desert pad
        [InlineData("Kerbin", 45.2897, 136.1103, true)]      // the woomerang
        [InlineData("Kerbin", -1.5178, -71.85, true)]        // along the island airfield
        [InlineData("Kerbin", -1.5178, -71.5, false)]
        public void NothingLeftInALaunchArea_IsShown(string body, double lat, double lon, bool inside)
        {
            RivalFlightHeader header = OnGround(lat, lon, body);
            Assert.Equal(inside ? "launch-area" : null, Add(ref header));
        }

        /// <summary>
        /// Owner, 2026-11-14: nothing parks on a launch site. A ship whose pilot still walks beside it is not
        /// parked: it goes with him.
        /// </summary>
        [Theory]
        [InlineData(105, 240, -0.0980, 240.0)]    // he climbed out and walks 50 m away
        [InlineData(105, 9999, -0.0980, 3800.0)]  // an hour at most
        [InlineData(201, 240, -0.0980, null)]     // a flight that began later
        [InlineData(105, 199, -0.0980, null)]     // he was back before
        [InlineData(105, 240, 0.4, null)]         // 50 km away
        public void AShipOnALaunchSite_StaysWhileItsPilotIsOutside(double from, double to, double lat, double? until)
        {
            RivalFlightHeader ship = OnGround(-0.0972, -74.5577, "Kerbin"), pilot = OnGround(lat, 285.4423, "Kerbin");
            pilot.RecordingId = "pilot";
            pilot.StartUT = from;
            pilot.EndUT = to;
            Assert.Equal(until.HasValue ? null : "launch-area", Add(ref ship, mission: new[] { ship, pilot }));
            Assert.Equal(until, ship.LeftoverUntilUT);
        }

        [Fact]
        public void AShipOnALaunchSite_IsNotKept_ByWhatFlewAway_FellOff_OrCannotBeSeen()
        {
            RivalFlightHeader ship = OnGround(-0.0972, -74.5577, "Kerbin"), rocket = InOrbit(), piece = OnGround(-0.0972, -74.5577, "Kerbin"), unseen = piece;
            rocket.EndUT = piece.EndUT = unseen.EndUT = 300;
            piece.IsDebris = true;
            unseen.Playable = false;
            Assert.Equal("launch-area", Add(ref ship, mission: new[] { ship, rocket, piece, unseen }));
        }

        [Fact]
        public void TheOwnersEndOfAShip_ComesFirst()
        {
            RivalFlightHeader ship = OnGround(-0.0972, -74.5577, "Kerbin"), pilot = OnGround(-0.0972, -74.5577, "Kerbin");
            pilot.EndUT = 300;
            Assert.Null(Add(ref ship, 250, mission: new[] { ship, pilot }));
            Assert.Equal(250, ship.LeftoverUntilUT);
        }

        [Fact]
        public void TheOtherLaunchAreas_AreWhereSinglePlayerHasThem()
        {
            foreach (LaunchSiteCircle site in LaunchSiteExclusionZones.FallbackAltSiteCircles)
                Assert.True(SiteTable.IsInLaunchArea("Kerbin", site.Latitude, site.Longitude), site.SiteName);
            Assert.Equal(LaunchSiteExclusionZones.FallbackAltSiteCircles.Length, SiteTable.OtherLaunchAreas.Count);
            foreach (SiteRow row in SiteTable.Get(RaceFormat.SiteTableKerbinEquator1))
                Assert.True(SiteTable.IsInLaunchArea("Kerbin", row.PadLatitude, row.PadLongitude));
        }

        // ------------------------------------------------------------------ the flight that carries it

        [Fact]
        public void InOrbit_TheEngineMovesTheGhostAlongTheLastOrbit()
        {
            RivalFlight flight = Left(InOrbit());
            Open(flight, new List<OrbitSegment>(), At(100, 0, 0, 80000, "Kerbin"), At(190, 0, 5, 80000, "Kerbin"));
            Assert.Equal(200, flight.FlightEndUT);
            Assert.Equal(Until, flight.EndUT);
            Assert.False(GhostPlaybackEngine.ShouldUseOrbitTailPlayback(flight, 190));
            foreach (double ut in new[] { 191.0, 200, 201, 5000, Until })
            {
                Assert.True(GhostPlaybackEngine.TryFindOrbitTailPlaybackSegment(flight, ut, out OrbitSegment segment, out _));
                Assert.Equal(700000, segment.semiMajorAxis);
            }
            Assert.False(GhostPlaybackEngine.ShouldUseOrbitTailPlayback(flight, Until + 1));
        }

        [Fact]
        public void InOrbit_TheRecordedOrbitsAreKept_AndTheLastAttitudeGoesOn()
        {
            RivalFlight flight = Left(InOrbit());
            var recorded = new OrbitSegment
            {
                startUT = 150, endUT = 200, semiMajorAxis = 800000, eccentricity = 0.1, epoch = 150, bodyName = "Kerbin",
                orbitalFrameRotation = new Quaternion(0f, 0.6f, 0f, 0.8f),
            };
            Open(flight, new List<OrbitSegment> { recorded }, At(100, 0, 0, 80000, "Kerbin"), At(150, 0, 5, 80000, "Kerbin"));
            Assert.Equal(new[] { 800000.0, 700000.0 }, flight.OrbitSegments.Select(s => s.semiMajorAxis));
            Assert.Equal(200, flight.OrbitSegments[1].startUT);
            Assert.Equal(recorded.orbitalFrameRotation, flight.OrbitSegments[1].orbitalFrameRotation);
        }

        [Fact]
        public void OnTheGround_TheGhostStaysAtTheLastPoint()
        {
            RivalFlight flight = Left(OnGround());
            Open(flight, new List<OrbitSegment>(), At(100, 9, 20, 9000), At(199.5, 10, 20));
            Assert.Empty(flight.OrbitSegments);
            Assert.Equal(199.5, GhostPlaybackEngine.ResolveRecordingEndpointPlaybackUT(flight));
            Assert.False(GhostPlaybackEngine.ShouldUseOrbitTailPlayback(flight, 5000));
            Assert.False(flight.IsNotDrawnAt(5000));
            // A fast warp hides it on its way, and from its end on it is a parked ship.
            Assert.True(GhostPlaybackLogic.ShouldSuppressGhostMeshAtWarp(1000f, flight, 150));
            Assert.False(GhostPlaybackLogic.ShouldSuppressGhostMeshAtWarp(1000f, flight, 5000));
            Assert.True(GhostPlaybackLogic.ShouldSuppressGhostMeshAtWarp(1000f, flight, Until + 1));
            int index = -1;
            Assert.True(TrajectoryMath.InterpolatePoints(flight.Points, ref index, 5000, out _, out TrajectoryPoint after, out float t));
            Assert.Equal(199.5, after.ut);
            Assert.Equal(1f, t);
        }

        [Theory]
        [InlineData(10.0, 20.0, 9000.0, "Mun")]
        [InlineData(12.0, 20.0, 500.0, "Mun")]
        [InlineData(10.0, 20.0, 500.0, "Minmus")]
        public void OnTheGround_AGhostWhosePointsStopElsewhere_IsNotDrawnThere(double lat, double lon, double alt, string body)
        {
            RivalFlight flight = Left(OnGround());
            Open(flight, new List<OrbitSegment>(), At(100, 9, 20, 9000, body), At(150, lat, lon, alt, body));
            Assert.False(flight.IsNotDrawnAt(150));
            Assert.True(flight.IsNotDrawnAt(5000));
            Assert.False(flight.StandsOnTheGroundAt(5000));
            // The end is the engine's to say.
            Assert.False(flight.IsNotDrawnAt(Until + 1));
        }

        [Fact]
        public void WhatOthersBrokeOffIt_GoesAtThatDate_AndACopyOfTheFlightBeginsWhole()
        {
            RivalFlightHeader header = OnGround();
            Assert.True(RivalLeftover.TryAdd(ref header, new StandingLeftover
            {
                RecordingId = header.RecordingId, FromUT = header.EndUT, UntilUT = Until,
                Lost = new List<StandingLoss> { new StandingLoss { UT = 500, Parts = new List<uint> { 4, 5 } }, new StandingLoss { UT = 900, Parts = new List<uint> { 6 } } },
            }, Bodies, out string dropped), dropped);
            var flight = new RivalFlight(header);
            var staged = new List<PartEvent> { new PartEvent { ut = 150, partPersistentId = 9, eventType = PartEventType.Decoupled } };
            Assert.True(flight.AttachPayload(new RivalFlightPayload { Points = new List<TrajectoryPoint> { At(100, 10, 20), At(200, 10, 20) }, PartEvents = staged },
                Bodies, out string reason), reason);
            string Events(RivalFlight of) => string.Join(" ", of.PartEvents.Select(e => e.ut + ":" + e.partPersistentId + e.eventType));
            Assert.Equal("150:9Decoupled 500:4InventoryPartRemoved 500:5InventoryPartRemoved 900:6InventoryPartRemoved", Events(flight));
            Assert.Equal(200, flight.FlightEndUT);
            Assert.Single(staged);
            RivalFlight again = flight.MovedCopy(new RivalMove { Seconds = 10000, ShownFromUT = double.NegativeInfinity, ShownUntilUT = double.PositiveInfinity, DrawnUntilUT = 11000 }, Bodies);
            Assert.Equal("10150:9Decoupled", Events(again));
        }

        [Fact]
        public void APayloadThatGoesOnLonger_MovesTheFlightsOwnEnd()
        {
            RivalFlight flight = Left(OnGround());
            Open(flight, new List<OrbitSegment>(), At(100, 10, 20), At(300, 10, 20));
            Assert.Equal(300, flight.FlightEndUT);
            Assert.False(flight.IsLeftoverAt(300));
            Assert.True(flight.IsLeftoverAt(300.1));
            Assert.Equal(Until, flight.EndUT);
        }

        // ------------------------------------------------------------------ when its files are opened

        private static string VerdictAt(RivalFlight flight, double ut, bool? near)
        {
            var verdicts = new RivalLaneVerdict[1];
            var flags = new TrajectoryPlaybackFlags[1];
            RivalLaneFrame.ComputeFlags(new[] { flight }, ut, 30, p => true, flags, verdicts, near.HasValue ? f => near.Value : (Func<RivalFlight, bool>)null);
            Assert.Equal(Until, flags[0].chainEndUT);
            Assert.Equal(verdicts[0] != RivalLaneVerdict.Play, flags[0].skipGhost);
            return verdicts[0].ToString();
        }

        [Fact]
        public void ALeftover_IsOpenedOnlyNearThePlayer_AndPlaysWhenItIsOpen()
        {
            RivalFlight flight = Left(OnGround());
            Assert.Equal("Pending", VerdictAt(flight, 200, false));
            Assert.Equal("Far", VerdictAt(flight, 200.1, false));
            Assert.Equal("Far", VerdictAt(flight, 200.1, null));
            Assert.Equal("Pending", VerdictAt(flight, 200.1, true));
            Assert.Equal("OutsideWindow", VerdictAt(flight, Until + 1, true));
            Open(flight, new List<OrbitSegment>(), At(100, 10, 20), At(200, 10, 20));
            Assert.Equal("Play", VerdictAt(flight, 5000, false));
            Assert.Equal("Play", VerdictAt(flight, Until + 1, false));
        }

        [Fact]
        public void AFlightAboutToLaunch_IsOpenedBeforeWhatOthersLeft()
        {
            RivalFlight left = Left(OnGround());
            RivalFlight soon = RivalPlaybackPolicyTests.RivalFlightHeaderOnly("bo", "soon", 1020, 2000);
            var into = new List<RivalFlight>();
            RivalLaneFrame.SelectOpens(new[] { left, soon }, 1000, 30, p => true, 5, into, f => true);
            Assert.Equal(new[] { soon, left }, into);
            RivalLaneFrame.SelectOpens(new[] { left, soon }, 1000, 30, p => true, 5, into, f => false);
            Assert.Equal(new[] { soon }, into);
        }

        [Fact]
        public void TheRange_IsMeasuredTwiceASecond_ForWhatIsNotOpen()
        {
            RivalFlight close = Left(OnGround()), away = Left(OnGround()), nowhere = Left(OnGround()), opened = Left(OnGround());
            Open(opened, new List<OrbitSegment>(), At(100, 10, 20), At(200, 10, 20));
            RivalFlight running = RivalPlaybackPolicyTests.RivalFlightHeaderOnly("bo", "running", 100, 2000);
            var flights = new[] { close, away, nowhere, opened, running };
            var asked = new List<RivalFlight>();
            double closeAt = RivalLeftoverRange.OpenMeters;
            var range = new RivalLeftoverRange();
            void Tick(double real) => range.Tick(flights, 1000, real, (f, ut) =>
            {
                asked.Add(f);
                return f == close ? closeAt : f == away ? RivalLeftoverRange.OpenMeters + 1 : double.NaN;
            });
            Tick(10);
            Assert.Equal(new[] { close, away, nowhere }, asked);
            Assert.Equal(new[] { close }, flights.Where(range.IsNear));
            closeAt = 1e9;
            Tick(10.4);
            Assert.True(range.IsNear(close));
            Tick(10.5);
            Assert.False(range.IsNear(close));
        }

        [Fact]
        public void ADistanceThatThrows_IsFarAway_AndTheOthersAreMeasured()
        {
            RivalFlight bad = Left(OnGround()), good = Left(OnGround());
            var range = new RivalLeftoverRange();
            range.Tick(new[] { bad, good }, 1000, 10, (f, ut) => f == bad ? throw new InvalidOperationException("no body") : 5.0);
            Assert.False(range.IsNear(bad));
            Assert.True(range.IsNear(good));
        }

        [Fact]
        public void WhatRivalsLeft_NeverFillsTheRoomOfTheFlights()
        {
            var room = new RivalGhostRoom();
            room.Begin(0);
            int placed = 0;
            while (room.Take(false, leftover: true))
                placed++;
            Assert.Equal(RivalGhostRoom.MaxGhosts - RivalGhostRoom.KeptForFlights, placed);
            for (int i = 0; i < RivalGhostRoom.KeptForFlights; i++)
                Assert.True(room.Take(false));
            Assert.False(room.Take(false));
            Assert.True(room.Take(true, leftover: true));
        }

        // ------------------------------------------------------------------ on the map

        [Fact]
        public void OnTheMap_ItStandsWithNoFileOpened()
        {
            RivalFlight orbit = Left(InOrbit()), ground = Left(OnGround());
            int index = -1;
            foreach (RivalFlight flight in new[] { orbit, ground })
            {
                Assert.Equal(RivalMapKind.None, RivalMapPresence.Decide(flight, 200, true, ref index).PlaceKind);
                Assert.Equal(RivalMapKind.None, RivalMapPresence.Decide(flight, 201, false, ref index).PlaceKind);
                Assert.Equal(RivalMapKind.None, RivalMapPresence.Decide(flight, Until + 1, true, ref index).PlaceKind);
            }
            RivalMapPlace inOrbit = RivalMapPresence.Decide(orbit, 201, true, ref index);
            Assert.Equal(RivalMapKind.Orbit, inOrbit.PlaceKind);
            Assert.Equal(700000, inOrbit.Segment.semiMajorAxis);
            Assert.Equal("Kerbin", inOrbit.BodyName);
            RivalMapPlace onGround = RivalMapPresence.Decide(ground, Until, true, ref index);
            Assert.Equal(RivalMapKind.Sample, onGround.PlaceKind);
            Assert.Equal(10, onGround.Sample.latitude);
            Assert.Equal(20, onGround.Sample.longitude);
            Assert.Equal(500, onGround.Sample.altitude);
            Assert.Equal("Mun", onGround.BodyName);
        }
    }
}
