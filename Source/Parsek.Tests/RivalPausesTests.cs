using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// <see cref="RivalPauses"/> (multiplayer, todo MP-RIVAL-CONTINUATION-COAST): a rival's ship is drawn through the time
    /// between two pieces of its flight that nobody recorded.
    /// </summary>
    [Collection("Sequential")]
    public class RivalPausesTests : IDisposable
    {
        private const double Ends = 200.0;
        private const double KerbinAir = 70000.0;

        public RivalPausesTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => { };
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
            known.AtmosphereTop = name == "Kerbin" ? KerbinAir : 0.0;
            return known;
        }

        private static RivalFlightHeader Header(string id, double start, double end, int index = 0, string chain = "chain", int branch = 0)
            => new RivalFlightHeader
            {
                PlayerId = "ana", RecordingId = id, TreeId = "tree", VesselName = "Kerbal X", RecordingFormatVersion = 2, StartUT = start, EndUT = end,
                Playable = true, TerrainHeightAtEnd = double.NaN, ChainId = chain, ChainIndex = index, ChainBranch = branch,
            };

        private static TrajectoryPoint At(double ut, double altitude, string body = "Kerbin") => new TrajectoryPoint
        {
            ut = ut, bodyName = body, latitude = 1, longitude = 2, altitude = altitude, rotation = new Quaternion(0f, 0f, 0f, 1f),
            recordedGroundClearance = double.NaN,
        };

        private static OrbitSegment Orbit(double periapsisAltitude, double eccentricity = 0.01) => new OrbitSegment
        {
            startUT = 100, endUT = Ends, bodyName = "Kerbin", semiMajorAxis = (600000.0 + periapsisAltitude) / (1.0 - eccentricity),
            eccentricity = eccentricity, inclination = 5, meanAnomalyAtEpoch = 0.2, epoch = 100,
        };

        // Ends at 200 in the air, or on the orbit, or on the ground.
        private static RivalFlight Piece(double? goesOnUT, OrbitSegment? orbit = null, bool onGround = false, TerminalState? end = null,
            List<RivalUtWindow> notDrawn = null, double lastSampleUT = Ends)
        {
            RivalFlightHeader header = Header("a", 100, Ends);
            header.GoesOnUT = goesOnUT;
            header.TerminalStateValue = end;
            var flight = new RivalFlight(header);
            var points = new List<TrajectoryPoint> 
            {
                At(100, onGround ? 70 : 90000, orbit?.bodyName ?? "Kerbin"), At(lastSampleUT, onGround ? 70 : 95000, orbit?.bodyName ?? "Kerbin"),
            };
            var sections = new List<TrackSection>();
            if (onGround)
                sections.Add(new TrackSection
                {
                    environment = SegmentEnvironment.SurfaceStationary, referenceFrame = ReferenceFrame.Absolute, startUT = 100, endUT = Ends,
                    frames = points.ToList(),
                });
            Assert.True(flight.AttachPayload(new RivalFlightPayload
            {
                Points = points, TrackSections = sections, NotDrawnWindows = notDrawn,
                OrbitSegments = orbit.HasValue ? new List<OrbitSegment> { orbit.Value } : new List<OrbitSegment>(),
                GhostVisualSnapshot = new ConfigNode("VESSEL"),
            }, Bodies, out string reason), reason);
            return flight;
        }

        private static RivalMapPlace OnMap(RivalFlight flight, double ut)
        {
            int sample = -1;
            return RivalMapPresence.Decide(flight, ut, true, ref sample);
        }

        // ------------------------------------------------------------------ which pauses

        [Fact]
        public void APieceIsToldWhenItsFlightGoesOn_WhereNobodyRecordedTheTimeBetween()
        {
            RivalFlightHeader wreck = Header("wreck", 0, 10, 0, "crash"), debris = Header("debris", 0, 10, 0, "bits");
            wreck.TerminalStateValue = TerminalState.Destroyed;
            debris.IsDebris = true;
            var mission = new List<RivalFlightHeader>
            {
                Header("third", 1000, 1100, 5), Header("first", 100, 200, 0), Header("second", 900, 999.8, 2), Header("side", 201, 300, 1, branch: 1),
                Header("alone", 0, 10, 0, null), Header("other", 250, 300, 1, null), wreck, Header("after", 50, 60, 1, "crash"),
                debris, Header("later", 50, 60, 1, "bits"),
            };
            RivalPauses.Find(mission);
            // The cut at 1000 is RivalSeams' own.
            Assert.Equal(new (string, double?)[] { ("first", 900.0) },
                mission.Where(h => h.GoesOnUT.HasValue).Select(h => (h.RecordingId, h.GoesOnUT)));
        }

        /// <summary>The ship was elsewhere in between, and nobody here can say where.</summary>
        [Fact]
        public void APieceThatThisGameCannotPlay_IsNoPause()
        {
            RivalFlightHeader broken = Header("broken", 900, 5000, 0, null);
            broken.Playable = false;
            var mission = new List<RivalFlightHeader> { Header("first", 100, 200, 0), broken, Header("last", 9000, 9100, 2), Header("end", 9900, 9950, 3) };
            RivalPauses.Find(mission);
            Assert.Equal(new double?[] { null, null, 9900, null }, mission.Select(h => h.GoesOnUT));
        }

        /// <summary>A pause may last for years: such a ship gives way to one that launches.</summary>
        [Fact]
        public void AShipInAPause_IsOpenedAfterTheFlights()
        {
            RivalFlightHeader standing = Header("a", 100, Ends);
            standing.GoesOnUT = 90000;
            var paused = new RivalFlight(standing);
            RivalFlight soon = RivalPlaybackPolicyTests.RivalFlightHeaderOnly("bo", "soon", 1020, 2000);
            Assert.False(paused.IsDrawnOnAt(Ends));
            Assert.True(paused.IsDrawnOnAt(1000));
            var into = new List<RivalFlight>();
            RivalLaneFrame.SelectOpens(new[] { paused, soon }, 1000, 30, p => true, 5, into);
            Assert.Equal(new[] { soon, paused }, into);
        }

        // ------------------------------------------------------------------ how it gets through

        [Fact]
        public void OnAnOrbitThatStaysUp_ItCoastsUntilTheNextPiece()
        {
            OrbitSegment orbit = Orbit(80000);
            RivalFlight flight = Piece(5000, orbit);
            Assert.Equal(5000, flight.EndUT);
            Assert.Equal(Ends, flight.FlightEndUT);
            Assert.False(flight.StandsInAPause);
            Assert.False(flight.IsLeftoverAt(3000));
            OrbitSegment added = flight.OrbitSegments.Last();
            Assert.Equal((Ends, 5000.0), (added.startUT, added.endUT));
            Assert.Equal((orbit.semiMajorAxis, orbit.epoch, orbit.meanAnomalyAtEpoch), (added.semiMajorAxis, added.epoch, added.meanAnomalyAtEpoch));
            RivalMapPlace place = OnMap(flight, 3000);
            Assert.Equal(RivalMapKind.Orbit, place.PlaceKind);
            Assert.Equal(Ends, place.Segment.startUT);
        }

        /// <summary>Its files are opened for a player who comes in the pause.</summary>
        [Fact]
        public void BeforeItsFilesAreOpen_TheDateAloneCounts()
        {
            RivalFlightHeader header = Header("a", 100, Ends);
            header.GoesOnUT = 5000;
            var flight = new RivalFlight(header);
            Assert.Equal(5000, flight.EndUT);
            Assert.Equal(Ends, flight.FlightEndUT);
            Assert.Equal(RivalMapKind.None, OnMap(flight, 3000).PlaceKind);
        }

        [Theory]
        // Into the air, and too near above it.
        [InlineData(30000, 204, true)]
        [InlineData(30000, 206, false)]
        [InlineData(70500, 5000, false)]
        public void OnAnOrbitThatComesDown_ItStandsForAFewSecondsAlone(double periapsisAltitude, double nextUT, bool stands)
        {
            RivalFlight flight = Piece(nextUT, Orbit(periapsisAltitude));
            Assert.Equal(stands ? nextUT : Ends, flight.EndUT);
            Assert.Equal(stands, flight.StandsInAPause);
            // In the air it is no parked ship: a fast warp hides it.
            Assert.False(flight.StandsOnTheGroundAt(203));
            Assert.Single(flight.OrbitSegments);
            Assert.Equal(stands ? RivalMapKind.Sample : RivalMapKind.None, OnMap(flight, 203).PlaceKind);
        }

        [Theory]
        [InlineData(null)]
        [InlineData(TerminalState.Landed)]
        public void OnTheGround_ItStandsForAsLongAsItTakes(TerminalState? end)
        {
            RivalFlight flight = Piece(90000, onGround: true, end: end);
            Assert.Equal(90000, flight.EndUT);
            RivalMapPlace place = OnMap(flight, 80000);
            Assert.Equal(RivalMapKind.Sample, place.PlaceKind);
            Assert.Equal(70, place.Sample.altitude, 6);
            Assert.False(GhostPlaybackLogic.ShouldSuppressGhostMeshAtWarp(1000f, flight, 80000));
            Assert.False(flight.StandsOnTheGroundAt(90000.1));
        }

        [Fact]
        public void ItEndsWhereItEnded_WhenNobodyKnowsWhereItWas_OrItWasRecovered()
        {
            var unknown = new List<RivalUtWindow> { new RivalUtWindow { StartUT = 150, EndUT = Ends } };
            Assert.Equal(Ends, Piece(204, onGround: true, notDrawn: unknown).EndUT);
            Assert.Equal(Ends, Piece(5000, onGround: true, end: TerminalState.Recovered).EndUT);
            // Its last sample is long before its end, and no orbit goes on from it.
            Assert.Equal(Ends, Piece(204, Orbit(30000), lastSampleUT: 150).EndUT);
            Assert.Equal(Ends, Piece(null, Orbit(80000)).EndUT);
        }

        [Fact]
        public void AShipOnItsWayOutOfTheBodysReach_IsDrawnToTheEdge()
        {
            OrbitSegment open = Orbit(400000, 1.5);
            RivalFlight flight = Piece(1e8, open);
            open.startUT = Ends;
            UnrecordedCoastBridge.BridgeBody kerbin = Bodies("Kerbin").Value;
            double edge = RivalLeftover.LeavesBodyUT(open, kerbin.Rotation.GravParameter, kerbin.SphereOfInfluence);
            Assert.InRange(edge, 1000, 1e7);
            Assert.Equal(edge, flight.EndUT, 3);
        }

        /// <summary>A ship that leaves the Sun stays on its path, as its owner sees it (main's ESCAPE-END-SHIP-NOT-SHOWN-WHILE-IT-WAITS).
        /// One that leaves a planet, and one whose closed orbit comes down, have no orbit to stay on.</summary>
        [Theory]
        [InlineData("Sun", 3.0, 0.2, true)]
        [InlineData("Sun", 0.5, 0.2, false)]
        // Inbound, past the Sun's air; then into it.
        [InlineData("Sun", 3.0, -0.2, true)]
        [InlineData("Sun", 3.0, -2000.0, false, 1e6)]
        [InlineData("Kerbin", 3.0, 0.2, false, 1e6)]
        public void AShipThatLeavesTheSun_StaysOnItsPath(string body, double eccentricity, double meanAnomaly, bool drawn, double periapsis = 2e9)
        {
            OrbitSegment orbit = Orbit(0);
            orbit.bodyName = body;
            orbit.eccentricity = eccentricity;
            orbit.semiMajorAxis = periapsis / (1.0 - eccentricity);
            orbit.meanAnomalyAtEpoch = meanAnomaly;
            RivalFlight flight = Piece(5e7, orbit, end: TerminalState.SubOrbital);
            Assert.Equal(drawn ? 5e7 : Ends, flight.EndUT);
            Assert.Equal(drawn ? RivalMapKind.Orbit : RivalMapKind.None, OnMap(flight, 1e6).PlaceKind);
        }

        [Fact]
        public void ALaunchOfALoop_HasNoPauseOfTheFlight()
        {
            RivalFlight again = Piece(5000, Orbit(80000)).MovedCopy(new RivalMove
            {
                Seconds = 1000, ShownFromUT = double.NegativeInfinity, ShownUntilUT = double.PositiveInfinity,
            }, Bodies);
            Assert.Equal(Ends + 1000, again.EndUT);
            Assert.Single(again.OrbitSegments);
        }

        // ------------------------------------------------------------------ the next piece

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void TheNextPieceTakesOverFromIt_AsAtACut(bool coasts)
        {
            double nextUT = coasts ? 5000 : 90000;
            RivalFlight before = coasts ? Piece(nextUT, Orbit(80000)) : Piece(nextUT, onGround: true);
            var next = new RivalFlight(Header("b", nextUT, nextUT + 100, 1));
            Assert.True(next.AttachPayload(new RivalFlightPayload
            {
                Points = new List<TrajectoryPoint> { At(nextUT, 90000), At(nextUT + 100, 90000) }, GhostVisualSnapshot = new ConfigNode("VESSEL"),
            }, Bodies, out string reason), reason);
            var seams = new RivalSeams(new[] { before, next }, i => -1, (a, b) => true);
            var flags = new TrajectoryPlaybackFlags[2];
            seams.Stamp(nextUT + 0.02, flags, i => true);
            Assert.True(flags[1].isChainSeamSuccessor);
            Assert.Equal(GhostSeamRefusal.None, seams.PairOf(1).refusal);
        }
    }
}
