using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// A rival's loop drawn in this game (multiplayer R7-12; design 7.7): which flight a date asks for, that a moved
    /// flight is the flown one later, and what a scene holds in its places as the clock runs, jumps and races.
    /// </summary>
    [Collection("Sequential")]
    public class RivalLoopShipTests : IDisposable
    {
        private const double Day = 21549.425;
        private readonly List<string> logLines = new List<string>();

        public RivalLoopShipTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        // ------------------------------------------------------------------ a flight of 100 to 900, in orbit from 300 on

        private static TrajectoryPoint At(double ut, double longitude, double altitude)
            => new TrajectoryPoint
            {
                ut = ut, longitude = longitude, altitude = altitude, bodyName = "Kerbin", rotation = new Quaternion(0f, 0f, 0f, 1f),
                recordedGroundClearance = double.NaN,
            };

        private static OrbitSegment Orbit(double startUT, double endUT)
            => new OrbitSegment
            {
                startUT = startUT, endUT = endUT, semiMajorAxis = 700000, eccentricity = 0.01, epoch = startUT, meanAnomalyAtEpoch = 0.3,
                bodyName = "Kerbin",
            };

        private static RivalFlight Flown(TerminalState end = TerminalState.Orbiting, string rec = "a")
        {
            return new RivalFlight(new RivalFlightHeader
            {
                PlayerId = "ana", RecordingId = rec, VesselName = "Ship " + rec, StartUT = 100, EndUT = 900, Playable = true, TerminalStateValue = end,
                TerrainHeightAtEnd = double.NaN, TerminalOrbitBody = end == TerminalState.Orbiting ? "Kerbin" : null, TerminalOrbitSemiMajorAxis = 700000,
                TerminalOrbitEccentricity = 0.01, TerminalOrbitMeanAnomalyAtEpoch = 0.3, TerminalOrbitEpoch = 300,
            });
        }

        private static RivalFlight Opened(RivalFlight flight)
        {
            List<TrajectoryPoint> climb() => new List<TrajectoryPoint> { At(100, -74, 70), At(200, -70, 20000), At(300, -60, 80000) };
            Assert.True(flight.AttachPayload(new RivalFlightPayload
            {
                Points = climb(),
                OrbitSegments = new List<OrbitSegment> { Orbit(300, 900) },
                TrackSections = new List<TrackSection>
                {
                    new TrackSection { referenceFrame = ReferenceFrame.Absolute, startUT = 100, endUT = 300, frames = climb() },
                    new TrackSection { referenceFrame = ReferenceFrame.OrbitalCheckpoint, startUT = 300, endUT = 900, checkpoints = new List<OrbitSegment> { Orbit(300, 900) } },
                },
                PartEvents = new List<PartEvent> { new PartEvent { ut = 150, partPersistentId = 7 } },
                NotDrawnWindows = new List<RivalUtWindow> { new RivalUtWindow { StartUT = 210, EndUT = 220 } },
            }, RivalFlightFlattenTests.Body, out string reason), reason);
            return flight;
        }

        private static RivalLoopShip Ship(RivalFlight flown, params StandingLoop[] loops)
        {
            var ship = new RivalLoopShip(flown);
            foreach (StandingLoop loop in loops)
                ship.Add(loop, loop.Ships[0], loop.Ships[0].DrawnUntilUT);
            return ship;
        }

        private static StandingLoop Row(double first = 50000, double every = Day, double? from = null, double? until = null, double drawn = 1000,
            double end = 900, double start = 100)
        {
            var loop = new StandingLoop { TreeId = "t", FirstUT = first, EverySeconds = every, StartUT = 100, FromUT = from ?? first, UntilUT = until };
            loop.Ships.Add(new StandingLoopShip { RecordingId = "a", StartUT = start, EndUT = end, DrawnUntilUT = drawn });
            return loop;
        }

        // ------------------------------------------------------------------ which launch

        [Theory]
        [InlineData(0, 0)] // before the first: the first is to come
        [InlineData(50000, 0)]
        [InlineData(50900, 0)] // drawn on where the flight left it
        [InlineData(50901, 1)]
        [InlineData(50000 + Day, 1)]
        [InlineData(50000 + 1000 * Day + 450, 1000)]
        public void ADate_AsksForTheFlightUnderWay_ElseTheNext(double ut, double number)
        {
            RivalLaunch launch = Ship(Flown(), Row()).At(ut);
            Assert.True(launch.Exists);
            Assert.Equal(number, launch.Number);
            Assert.Equal(50000 + number * Day, launch.StartUT, 6);
            Assert.Equal(launch.StartUT + 900, launch.EndUT, 6);
            Assert.Equal(launch.StartUT - 100, launch.Move.Seconds, 6);
        }

        [Fact]
        public void AStoppedLoop_ShowsItsLaunchesUpToThatDate_AndTheNewOneFromThere()
        {
            RivalLoopShip ship = Ship(Flown(), Row(until: 50000 + Day + 500), Row(first: 50000 + 3 * Day, every: 2 * Day));
            RivalLaunch cut = ship.At(50000 + Day + 100);
            Assert.Equal(1, cut.Number);
            Assert.Equal(50000 + Day + 500, cut.EndUT);
            RivalFlight copy = Flown().MovedCopy(cut.Move, RivalFlightFlattenTests.Body);
            Assert.True(copy.IsShownAt(50000 + Day + 499));
            Assert.False(copy.IsShownAt(50000 + Day + 500));

            RivalLaunch later = ship.At(50000 + Day + 500);
            Assert.Equal((1, 0.0, 50000 + 3 * Day), (later.Row, later.Number, later.StartUT));
            Assert.Equal(1, ship.At(50000 + 3 * Day + 901).Number);
            Assert.False(Ship(Flown(), Row(until: 60000)).At(60000).Exists);
            // One that would leave at the end of the loop does not leave.
            Assert.False(Ship(Flown(), Row(until: 50000 + Day)).At(51000).Exists);
        }

        [Fact]
        public void AChangedLoop_ShowsTheShipUnderWay_FromThatDateOnly()
        {
            RivalLaunch launch = Ship(Flown(), Row(from: 50200)).At(50200);
            Assert.Equal(50000, launch.StartUT);
            Assert.False(Flown().MovedCopy(launch.Move, RivalFlightFlattenTests.Body).IsShownAt(50199));
        }

        [Fact]
        public void TheFlightItself_IsNoLaunchOfItsLoop()
        {
            Assert.Equal(1, Ship(Flown(), Row(first: 100, from: 100)).At(0).Number);
        }

        [Fact]
        public void WhatTheLoopLeavesOut_IsCut_WithoutAnEnding()
        {
            RivalMove part = Ship(Flown(), Row(start: 200, end: 800, drawn: 800)).At(0).Move;
            Assert.Equal((50100, 50700), (part.ShownFromUT, part.ShownUntilUT));
            RivalMove whole = Ship(Flown(), Row()).At(0).Move;
            Assert.Equal((double.NegativeInfinity, double.PositiveInfinity), (whole.ShownFromUT, whole.ShownUntilUT));
        }

        // ------------------------------------------------------------------ the moved flight

        [Fact]
        public void AMovedFlight_IsTheFlownOneLater_AndTheFlownOneStaysAsItIs()
        {
            RivalFlight flown = Opened(Flown());
            RivalFlight first = flown.MovedCopy(new RivalMove { Seconds = Day, ShownFromUT = double.NegativeInfinity, ShownUntilUT = double.PositiveInfinity,
                DrawnUntilUT = 1000 + Day }, RivalFlightFlattenTests.Body);
            // Written over by the next: what it says is the same as of one made anew.
            RivalMove move = new RivalMove { Seconds = 3 * Day, ShownFromUT = double.NegativeInfinity, ShownUntilUT = double.PositiveInfinity, DrawnUntilUT = 1000 + 3 * Day };
            RivalFlight anew = flown.MovedCopy(move, RivalFlightFlattenTests.Body), copy = flown.MovedCopy(move, RivalFlightFlattenTests.Body, first);

            foreach (RivalFlight each in new[] { anew, copy })
            {
                Assert.True(each.HasPayload && each.Playable);
                Assert.Same(flown, each.CopyOf);
                Assert.Equal("a/ana/again", each.RecordingId);
                Assert.Equal((100 + 3 * Day, 900 + 3 * Day, 1000 + 3 * Day), (each.StartUT, each.FlightEndUT, each.EndUT));
                Assert.Equal(flown.Points.Select(p => p.ut + 3 * Day), each.Points.Select(p => p.ut));
                Assert.Equal(flown.Points.Select(p => (p.longitude, p.altitude)), each.Points.Select(p => (p.longitude, p.altitude)));
                Assert.Equal(new[] { 300 + 3 * Day, 900 + 3 * Day }, each.OrbitSegments.Select(o => o.startUT));
                Assert.Equal(300 + 3 * Day, each.OrbitSegments[0].epoch);
                Assert.Equal(150 + 3 * Day, each.PartEvents.Single().ut);
                Assert.Equal(100 + 3 * Day, each.TrackSections[0].frames[0].ut);
                Assert.Equal(300 + 3 * Day, each.TrackSections[1].checkpoints[0].epoch);
                Assert.True(each.IsNotDrawnAt(215 + 3 * Day));
                Assert.False(each.IsNotDrawnAt(215));
            }
            Assert.Same(first.Points, copy.Points);
            Assert.Equal(new[] { 100.0, 200, 300 }, flown.Points.Select(p => p.ut));
            Assert.Equal(100, flown.TrackSections[0].frames[0].ut);
            Assert.Equal(300, flown.OrbitSegments.Single().epoch);
            Assert.True(flown.IsNotDrawnAt(215));
        }

        [Fact]
        public void WhatTheFlightItselfLeft_IsNoPartOfItsCopies()
        {
            RivalFlightHeader header = Flown().Header;
            header.LeftoverUntilUT = 1e12;
            RivalFlight flown = Opened(new RivalFlight(header));
            Assert.Equal(2, flown.OrbitSegments.Count);
            RivalFlight copy = flown.MovedCopy(new RivalMove { Seconds = Day, ShownFromUT = double.NegativeInfinity, ShownUntilUT = double.PositiveInfinity },
                RivalFlightFlattenTests.Body);
            Assert.Single(copy.OrbitSegments);
            Assert.Equal(900 + Day, copy.EndUT);
            Assert.False(copy.IsLeftoverAt(901 + Day));
        }

        // ------------------------------------------------------------------ the places of a scene

        private readonly HashSet<string> hidden = new HashSet<string>();
        private readonly List<int> replaced = new List<int>();

        private void Tick(RivalPlaces places, double ut, double lead = 60)
        {
            replaced.Clear();
            places.Tick(ut, lead, (slot, before) => replaced.Add(slot));
        }

        private static RivalPlaces Places(params RivalLoopShip[] ships)
        {
            RivalStore store = RivalStore.ForTesting("ana", new StandingLook { DisplayName = "Ana", Look = 1 }, ships.Select(s => s.AsFlown), loops: ships);
            return new RivalPlaces(store, RivalFlightFlattenTests.Body);
        }

        [Fact]
        public void AsTheClockRuns_OnePlaceHoldsLaunchAfterLaunch()
        {
            RivalFlight flown = Flown();
            RivalPlaces places = Places(Ship(flown, Row()));
            Assert.Equal(new[] { "a/ana", "a/ana/again" }, places.Flights.Select(f => f.RecordingId));
            Assert.False(places.IsLoop(0));
            Assert.True(places.IsLoop(1));

            // Nothing is opened for it until it is near, then the flight itself is, once.
            var wanted = new List<RivalFlight>();
            void Select(double ut) => RivalLaneFrame.SelectOpens(places.Flights, ut, 60, p => true, 5, wanted);
            Tick(places, 40000);
            Select(40000);
            Assert.Empty(wanted);
            Tick(places, 49950);
            Select(49950);
            Assert.Same(flown, Assert.Single(wanted).CopyOf);
            var opened = new List<RivalFlight>();
            var queue = new RivalOpenQueue(f => { opened.Add(f); return () => { Opened(f); return false; }; });
            for (int frame = 0; frame < 5; frame++)
            {
                Tick(places, 49950 + frame);
                queue.Tick(places.Flights, 49950 + frame, 60, p => true);
            }
            Assert.Same(flown, Assert.Single(opened));
            Assert.True(places.Flights[1].HasPayload);

            Tick(places, 50500);
            Assert.Empty(replaced);
            // Over: it stays a moment, then until the next is near.
            Tick(places, 50903);
            Assert.Empty(replaced);
            Tick(places, 50000 + Day - 61);
            Assert.Empty(replaced);
            Tick(places, 50000 + Day - 59);
            Assert.Equal(new[] { 1 }, replaced);
            Assert.Equal(50000 + Day, places.Flights[1].StartUT, 6);
            Assert.Same(flown, places.Flights[0]);
            for (int day = 2; day < 6; day++)
                Tick(places, 50000 + day * Day);
            Assert.Equal(50000 + 5 * Day, places.Flights[1].StartUT, 6);
            queue.Tick(places.Flights, 50000 + 5 * Day, 60, p => true);
            Assert.Single(opened);
            Assert.Contains(logLines, l => l.Contains("[INFO][RivalLane] loop ship player=ana rec=a launch=1 from="));

            // The player's own clock goes back.
            Tick(places, 50100);
            Assert.Equal(50000, places.Flights[1].StartUT, 6);
        }

        [Fact]
        public void InAFastClock_OneShipAFrameIsMadeAnew_AndTheyTakeTurns()
        {
            RivalPlaces places = Places(Enumerable.Range(0, 5).Select(i => Ship(Opened(Flown(rec: "r" + i)), Row())).ToArray());
            var turns = new HashSet<int>();
            for (int frame = 1; frame <= 10; frame++)
            {
                Tick(places, 50000 + frame * 7 * Day + 300);
                turns.Add(Assert.Single(replaced));
            }
            Assert.Equal(new[] { 5, 6, 7, 8, 9 }, turns.OrderBy(i => i));
            // As soon as the clock is slow again all of them are right.
            for (int frame = 0; frame < 5; frame++)
                Tick(places, 50000 + 100 * Day + 300);
            Assert.All(places.Flights.Skip(5), f => Assert.Equal(50000 + 100 * Day, f.StartUT, 6));
        }

        [Fact]
        public void TheEngineSkips_WhatTheLoopDoesNotShow()
        {
            RivalPlaces places = Places(Ship(Opened(Flown()), Row(until: 50500)));
            var flags = new TrajectoryPlaybackFlags[2];
            var verdicts = new RivalLaneVerdict[2];
            RivalLaneVerdict At(double ut)
            {
                Tick(places, ut);
                RivalLaneFrame.ComputeFlags(places.Flights, ut, 60, p => !hidden.Contains(p), flags, verdicts);
                return verdicts[1];
            }
            At(40000);
            Assert.Equal(RivalLaneVerdict.OutsideWindow, At(40000));
            At(50100);
            Assert.Equal(RivalLaneVerdict.Play, At(50100));
            Assert.Equal("a/ana/again", flags[1].recordingId);
            Assert.Equal(RivalLaneVerdict.NotDrawn, At(50500));
            Assert.Equal(RivalLaneVerdict.NotDrawn, At(90000));
            hidden.Add("ana");
            Assert.Equal(RivalLaneVerdict.Hidden, At(50100));
        }

        // ------------------------------------------------------------------ on the map

        [Fact]
        public void OnTheMap_ItIsWhereTheFlightWas_OneLaunchLater()
        {
            RivalFlight flown = Opened(Flown());
            int sample = -1;
            foreach (double ut in new[] { 150.0, 250, 300, 899 })
            {
                RivalLaunch launch = Ship(flown, Row()).At(ut + 5 * Day + 49900);
                RivalFlight copy = flown.MovedCopy(launch.Move, RivalFlightFlattenTests.Body);
                int a = -1, b = -1;
                RivalMapPlace then = RivalMapPresence.Decide(flown, ut, true, ref a), later = RivalMapPresence.Decide(copy, ut + launch.Move.Seconds, true, ref b);
                Assert.Equal(then.PlaceKind, later.PlaceKind);
                Assert.Equal(then.Sample.longitude, later.Sample.longitude, 9);
                Assert.Equal(then.Sample.altitude, later.Sample.altitude, 3);
                if (then.PlaceKind == RivalMapKind.Orbit)
                    Assert.Equal(then.Segment.epoch - ut, later.Segment.epoch - (ut + launch.Move.Seconds), 6);
            }
            // Left on its orbit until the loop takes it away; then nowhere.
            RivalFlight last = flown.MovedCopy(Ship(flown, Row()).At(0).Move, RivalFlightFlattenTests.Body);
            Assert.Equal(RivalMapKind.Orbit, RivalMapPresence.Decide(last, 50850, true, ref sample).PlaceKind);
            Assert.Equal(300 + 49900, RivalMapPresence.Decide(last, 50850, true, ref sample).Segment.epoch, 6);
            Assert.Equal(RivalMapKind.None, RivalMapPresence.Decide(last, 50901, true, ref sample).PlaceKind);
        }
    }
}
