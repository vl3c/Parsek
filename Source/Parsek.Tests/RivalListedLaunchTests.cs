using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// A rival's loop that tells each launch by itself (multiplayer R7-12; design 7.7): which launch a date asks for, and
    /// what a launch does to the flight: stretches that are left out, flown again, waited through or turned. That a ship then
    /// stands where its owner sees it is <c>LaunchListTests.AFriendSeesEachShip_WhereItsOwnerDoes</c>.
    /// </summary>
    [Collection("Sequential")]
    public class RivalListedLaunchTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();
        private static readonly double Period = RivalFlightFlattenTests.Body("Kerbin").Value.Rotation.RotationPeriod;

        public RivalListedLaunchTests()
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

        // ------------------------------------------------------------------ a flight of 100 to 900, in orbit from 300 to 700

        private static readonly Quaternion Tipped = TrajectoryMath.PureAngleAxis(40f, new Vector3(0.6f, 0f, 0.8f));

        private static TrajectoryPoint At(double ut, double longitude, double altitude)
            => new TrajectoryPoint { ut = ut, longitude = longitude, altitude = altitude, bodyName = "Kerbin", rotation = Tipped, recordedGroundClearance = double.NaN };

        private static OrbitSegment Orbit(double startUT, double endUT)
            => new OrbitSegment
            {
                startUT = startUT, endUT = endUT, semiMajorAxis = 700000, eccentricity = 0.01, epoch = 300, meanAnomalyAtEpoch = 0.3, longitudeOfAscendingNode = 350,
                bodyName = "Kerbin", orbitalFrameRotation = Tipped,
            };

        private static RivalFlight Flown(TerminalState end = TerminalState.Landed, bool opened = true, OrbitSegment endsLike = default(OrbitSegment))
        {
            var flight = new RivalFlight(new RivalFlightHeader
            {
                PlayerId = "ana", RecordingId = "a", VesselName = "Ship", StartUT = 100, EndUT = 900, Playable = true, TerminalStateValue = end,
                TerrainHeightAtEnd = double.NaN, TerminalPosition = new SurfacePosition { body = "Kerbin", longitude = 5, altitude = 60, rotation = Tipped },
                TerminalOrbitBody = endsLike.bodyName, TerminalOrbitInclination = endsLike.inclination, TerminalOrbitLAN = endsLike.longitudeOfAscendingNode,
                TerminalOrbitArgumentOfPeriapsis = endsLike.argumentOfPeriapsis,
            });
            if (!opened)
                return flight;
            List<TrajectoryPoint> climb() => new List<TrajectoryPoint> { At(100, -74, 70), At(200, -70, 20000), At(300, -60, 80000) };
            List<TrajectoryPoint> down() => new List<TrajectoryPoint> { At(700, 0, 80000), At(800, 4, 20000), At(900, 5, 60) };
            string reason;
            Assert.True(flight.AttachPayload(new RivalFlightPayload
            {
                Points = climb().Concat(down()).ToList(), OrbitSegments = new List<OrbitSegment> { Orbit(300, 700) },
                TrackSections = new List<TrackSection>
                {
                    new TrackSection { referenceFrame = ReferenceFrame.Absolute, startUT = 100, endUT = 300, frames = climb() },
                    new TrackSection { referenceFrame = ReferenceFrame.OrbitalCheckpoint, startUT = 300, endUT = 700, checkpoints = new List<OrbitSegment> { Orbit(300, 700) } },
                    new TrackSection { referenceFrame = ReferenceFrame.Absolute, startUT = 700, endUT = 900, frames = down() },
                },
                PartEvents = new[] { 90.0, 150, 500, 650, 750 }.Select(ut => new PartEvent { ut = ut, partPersistentId = 7 }).ToList(),
                NotDrawnWindows = new List<RivalUtWindow> { new RivalUtWindow { StartUT = 210, EndUT = 220 } },
            }, RivalFlightFlattenTests.Body, out reason), reason);
            return flight;
        }

        private static StandingLoopPart Part(double after, double recorded, double seconds, double turn = 0, bool stands = false, int orbit = -1)
            => new StandingLoopPart { AfterSeconds = after, RecordedUT = recorded, Seconds = seconds, TurnDegrees = turn, Stands = stands, Orbit = orbit };

        private static StandingLoop Loop(double[] launches, params StandingLoopPart[] parts)
        {
            var loop = new StandingLoop { TreeId = "t", FromUT = launches[0] };
            var way = new StandingLoopWay();
            var ship = new StandingLoopWayShip { RecordingId = "a" };
            ship.Parts.AddRange(parts.Length > 0 ? parts : new[] { Part(0, 100, 800) });
            way.Ships.Add(ship);
            loop.LoopWays.Add(way);
            loop.Launches.AddRange(launches.Select(ut => new StandingLoopLaunch { UT = ut, TurnDegrees = 66 }));
            return loop;
        }

        private static RivalLoopShip Ship(RivalFlight flown, params StandingLoop[] loops)
        {
            var ship = new RivalLoopShip(flown);
            foreach (StandingLoop loop in loops)
                ship.AddListed(loop);
            return ship;
        }

        private static RivalFlight Launch(RivalFlight flown, StandingLoop loop, RivalFlight over = null)
            => flown.MovedCopy(Ship(flown, loop).At(loop.Launches[0].UT).Move, RivalFlightFlattenTests.Body, over);

        // ------------------------------------------------------------------ which launch

        [Fact]
        public void ADate_AsksForTheLaunchUnderWay_ElseTheNext_AndAfterTheLastForNone()
        {
            RivalLoopShip ship = Ship(Flown(opened: false), Loop(new[] { 5000.0, 7000, 10000 }));
            Assert.Equal(new[] { 0.0, 0, 0, 1, 1, 2, 2 }, new[] { double.NegativeInfinity, 5000, 5800, 5801, 7500, 7801, 10800 }.Select(ut => ship.At(ut).Number));
            Assert.Equal((5000.0, 5800.0), (ship.At(5000).StartUT, ship.At(5000).EndUT));
            Assert.False(ship.At(10801).Exists);
        }

        [Fact]
        public void AStoppedLoop_AndAFriendWhoWentBack_EndTheShipAtThatDate()
        {
            StandingLoop stopped = Loop(new[] { 5000.0, 7000, 10000 }), after = Loop(new[] { 8000.0, 9500 });
            stopped.UntilUT = 7300;
            RivalLoopShip ship = Ship(Flown(), after, stopped);
            RivalLaunch cut = ship.At(7100);
            Assert.Equal((0, 1.0, 7300.0), (cut.Row, cut.Number, cut.EndUT));
            RivalFlight copy = ship.AsFlown.MovedCopy(cut.Move, RivalFlightFlattenTests.Body);
            Assert.False(copy.IsNotDrawnAt(7299));
            Assert.True(copy.IsNotDrawnAt(7300));
            Assert.Equal((1, 0.0, 8000.0), (ship.At(7300).Row, ship.At(7300).Number, ship.At(7300).StartUT));
            stopped.UntilUT = 10000;
            Assert.Equal(1, Ship(Flown(), stopped).At(7000).Number);
            Assert.False(Ship(Flown(), stopped).At(8000).Exists);
        }

        [Fact]
        public void ALoopTakenUpUnderWay_ShowsTheShipFromThatDate()
        {
            StandingLoop loop = Loop(new[] { 5000.0 });
            loop.FromUT = 5200;
            RivalFlight copy = Launch(Flown(), loop);
            Assert.True(copy.IsNotDrawnAt(5199));
            Assert.False(copy.IsNotDrawnAt(5250));
        }

        [Fact]
        public void ALaunchWithoutThisShip_AndTheFlightItself_AreNoLaunchesOfIt()
        {
            StandingLoop loop = Loop(new[] { 100.0, 2000, 4000 });
            var other = new StandingLoopWay();
            var ship = new StandingLoopWayShip { RecordingId = "b" };
            ship.Parts.Add(Part(0, 100, 900));
            other.Ships.Add(ship);
            loop.LoopWays.Add(other);
            loop.Launches[1].Way = 1;
            Assert.Equal(2, Ship(Flown(opened: false), loop).At(0).Number);
        }

        [Fact]
        public void InTheScene_AfterTheLastLaunch_TheShipIsGone()
        {
            RivalLoopShip ship = Ship(Flown(), Loop(new[] { 5000.0, 7000 }));
            var places = new RivalPlaces(RivalStore.ForTesting("ana", new StandingLook { DisplayName = "Ana", Look = 1 }, new[] { ship.AsFlown }, loops: new[] { ship }),
                RivalFlightFlattenTests.Body);
            var flags = new TrajectoryPlaybackFlags[2];
            var verdicts = new RivalLaneVerdict[2];
            RivalMapKind OnMap(double ut)
            {
                places.Tick(ut, 60, (slot, before) => { });
                RivalLaneFrame.ComputeFlags(places.Flights, ut, 60, p => true, flags, verdicts);
                int sample = -1;
                return RivalMapPresence.Decide(places.Flights[1], ut, true, ref sample).PlaceKind;
            }
            Assert.Equal(RivalMapKind.Sample, OnMap(5050));
            Assert.Equal(RivalMapKind.Orbit, OnMap(7300));
            Assert.Equal(7000, places.Flights[1].StartUT);
            Assert.Equal(RivalLaneVerdict.Play, verdicts[1]);
            Assert.Equal(RivalMapKind.None, OnMap(7801));
            Assert.Equal(RivalMapKind.None, OnMap(1e9));
            Assert.Equal(7000, places.Flights[1].StartUT);
        }

        // ------------------------------------------------------------------ the turn

        // Of the ground at a date, in space: eastward is the negative way round Unity's axis.
        private static Quaternion Ground(double ut) => TrajectoryMath.PureAngleAxis((float)-(360.0 * (ut / Period % 1.0)), Vector3.up);

        [Theory]
        [InlineData(0)]
        [InlineData(66)]
        [InlineData(-130)]
        public void InSpace_EverySurfaceIsTurnedByTheSameAngle(double beside)
        {
            RivalFlight flown = Flown();
            RivalFlight copy = Launch(flown, Loop(new[] { 50000.0 }, Part(0, 100, 800, beside)));
            double turn = 66 + beside, by = 49900;
            Assert.Equal(flown.Points.Count, copy.Points.Count);
            void Same(TrajectoryPoint was, TrajectoryPoint now)
            {
                Assert.Equal(was.ut + by, now.ut, 6);
                Assert.Equal(was.altitude, now.altitude);
                Assert.Equal(0, Math.IEEERemainder(now.longitude + 360 * now.ut / Period - (was.longitude + 360 * was.ut / Period) - turn, 360), 6);
                Vector3 nose = new Vector3(0.36f, 0.48f, 0.8f);
                Vector3 thenInSpace = TrajectoryMath.PureRotateVector(TrajectoryMath.PureMultiply(TrajectoryMath.PureAngleAxis((float)-turn, Vector3.up),
                    TrajectoryMath.PureMultiply(Ground(was.ut), was.rotation)), nose);
                Vector3 nowInSpace = TrajectoryMath.PureRotateVector(TrajectoryMath.PureMultiply(Ground(now.ut), now.rotation), nose);
                Assert.True((thenInSpace - nowInSpace).magnitude < 1e-3f, thenInSpace + " is " + nowInSpace);
            }
            for (int i = 0; i < copy.Points.Count; i++)
                Same(flown.Points[i], copy.Points[i]);
            for (int s = 0; s < 3; s++)
                for (int i = 0; i < (flown.TrackSections[s].frames?.Count ?? 0); i++)
                    Same(flown.TrackSections[s].frames[i], copy.TrackSections[s].frames[i]);
            foreach (OrbitSegment orbit in copy.OrbitSegments.Concat(copy.TrackSections[1].checkpoints))
            {
                Assert.Equal((300 + by, 700 + by, 300 + by), (orbit.startUT, orbit.endUT, orbit.epoch));
                Assert.Equal(0, Math.IEEERemainder(orbit.longitudeOfAscendingNode - 350 - turn, 360), 9);
                Assert.InRange(orbit.longitudeOfAscendingNode, 0, 360);
                Assert.Equal(Tipped, orbit.orbitalFrameRotation);
            }
            SurfacePosition place = copy.Header.EndPlace.Value;
            Assert.Equal(copy.Points.Last().longitude, place.longitude, 9);
            Assert.Equal(copy.Points.Last().rotation, place.rotation);
            Assert.True(copy.IsNotDrawnAt(215 + by) && !copy.IsNotDrawnAt(225 + by));
            Assert.Equal((50000.0, 50800.0), (copy.StartUT, copy.EndUT));
            Assert.Equal(new[] { 100.0, 200, 300, 700, 800, 900 }, flown.Points.Select(p => p.ut));
        }

        // Said without the product's own turn: an axis at a place over the resting ground, in Unity's axes, where a right-handed
        // turn is the negative one.
        private static Vector3 Away(double latitude, double longitude)
        {
            double lat = latitude * Math.PI / 180, lon = longitude * Math.PI / 180;
            return new Vector3((float)(Math.Cos(lat) * Math.Cos(lon)), (float)Math.Sin(lat), (float)(Math.Cos(lat) * Math.Sin(lon)));
        }

        private static Vector3 Periapsis(double inclination, double node, double argument)
            => TrajectoryMath.PureRotateVector(TrajectoryMath.PureMultiply(TrajectoryMath.PureAngleAxis((float)-node, Vector3.up),
                TrajectoryMath.PureMultiply(TrajectoryMath.PureAngleAxis((float)-inclination, Vector3.right), TrajectoryMath.PureAngleAxis((float)-argument, Vector3.up))), Vector3.right);

        private static Vector3 Normal(double inclination, double node)
            => TrajectoryMath.PureRotateVector(TrajectoryMath.PureMultiply(TrajectoryMath.PureAngleAxis((float)-node, Vector3.up),
                TrajectoryMath.PureAngleAxis((float)-inclination, Vector3.right)), Vector3.up);

        /// <summary>A launch into the tilted orbit of a station: places, attitudes, orbits and the orbit it ends on are turned about
        /// that axis first and about the pole then, once each.</summary>
        [Theory]
        [InlineData(-2.2, -59.8, 10.6, 0)]
        [InlineData(35, 170, -120, 0)]
        [InlineData(0, 20, 5, 0)]
        // The second or third turn it has there.
        [InlineData(35, 170, -120, 1)]
        [InlineData(0, 20, 5, 2)]
        public void ALaunchTurnedIntoAnotherPlane_IsTurnedSo_InSpace(double latitude, double longitude, double degrees, int number)
        {
            RivalFlight flown = Flown(endsLike: Orbit(0, 0));
            StandingLoopPart part = Part(0, 100, 800, 7);
            part.Tilt = number;
            StandingLoop loop = Loop(new[] { 50000.0 }, part);
            loop.Launches[0].Tilts.Add(new StandingLoopTilt { BodyName = "Mun", AxisLatitude = 80, AxisLongitude = 1, Degrees = 90 });
            for (int i = 0; i < number; i++)
                loop.Launches[0].Tilts.Add(new StandingLoopTilt { BodyName = "Kerbin", AxisLatitude = 90, AxisLongitude = 0, Degrees = 25 * i });
            loop.Launches[0].Tilts.Add(new StandingLoopTilt { BodyName = "Kerbin", AxisLatitude = latitude, AxisLongitude = longitude, Degrees = degrees });
            RivalFlight copy = Launch(flown, loop);
            Quaternion turned = TrajectoryMath.PureMultiply(TrajectoryMath.PureAngleAxis(-73f, Vector3.up), TrajectoryMath.PureAngleAxis((float)-degrees, Away(latitude, longitude)));
            void Near(Vector3 want, Vector3 got) => Assert.True((want - got).magnitude < 1e-3f, want + " is " + got);
            void Same(TrajectoryPoint was, TrajectoryPoint now)
            {
                Assert.Equal(was.altitude, now.altitude);
                Near(TrajectoryMath.PureRotateVector(TrajectoryMath.PureMultiply(turned, Ground(was.ut)), Away(was.latitude, was.longitude)),
                    TrajectoryMath.PureRotateVector(Ground(now.ut), Away(now.latitude, now.longitude)));
                foreach (Vector3 side in new[] { Vector3.forward, Vector3.up })
                    Near(TrajectoryMath.PureRotateVector(TrajectoryMath.PureMultiply(turned, TrajectoryMath.PureMultiply(Ground(was.ut), was.rotation)), side),
                        TrajectoryMath.PureRotateVector(TrajectoryMath.PureMultiply(Ground(now.ut), now.rotation), side));
            }
            Assert.Equal(6, copy.Points.Count);
            for (int i = 0; i < 6; i++)
                Same(flown.Points[i], copy.Points[i]);
            foreach (int s in new[] { 0, 2 })
                for (int i = 0; i < 3; i++)
                    Same(flown.TrackSections[s].frames[i], copy.TrackSections[s].frames[i]);
            OrbitSegment o = Orbit(0, 0);
            Vector3 low = TrajectoryMath.PureRotateVector(turned, Periapsis(o.inclination, o.longitudeOfAscendingNode, o.argumentOfPeriapsis));
            Vector3 normal = TrajectoryMath.PureRotateVector(turned, Normal(o.inclination, o.longitudeOfAscendingNode));
            foreach (OrbitSegment orbit in copy.OrbitSegments.Concat(copy.TrackSections[1].checkpoints))
            {
                Near(low, Periapsis(orbit.inclination, orbit.longitudeOfAscendingNode, orbit.argumentOfPeriapsis));
                Near(normal, Normal(orbit.inclination, orbit.longitudeOfAscendingNode));
            }
            RivalFlightHeader ends = copy.Header;
            Near(low, Periapsis(ends.TerminalOrbitInclination, ends.TerminalOrbitLAN, ends.TerminalOrbitArgumentOfPeriapsis));
            Near(normal, Normal(ends.TerminalOrbitInclination, ends.TerminalOrbitLAN));
        }

        [Fact]
        public void WrittenOverAnotherLaunch_ItSaysTheSame()
        {
            RivalFlight flown = Flown();
            StandingLoop waits = Loop(new[] { 5000.0 }, Part(0, 100, 0.5), Part(0.5, 100.5, 300, 0, true), Part(300.5, 100.5, 799.5));
            RivalFlight first = Launch(flown, waits), over = Launch(flown, Loop(new[] { 9000.0 }), first), anew = Launch(flown, Loop(new[] { 9000.0 }));
            Assert.Equal(anew.Points, over.Points);
            Assert.Equal(anew.OrbitSegments, over.OrbitSegments);
            Assert.Equal(anew.PartEvents.Select(e => e.ut), over.PartEvents.Select(e => e.ut));
            Assert.Equal(anew.TrackSections.Select(s => (s.startUT, s.endUT, s.frames?.Count)), over.TrackSections.Select(s => (s.startUT, s.endUT, s.frames?.Count)));
        }

        // ------------------------------------------------------------------ waits

        [Fact]
        public void AWaitCutShort_LeavesItsOrbitOut_AndWhatHappenedInItHasHappened()
        {
            // 400 to 600 of the recording is left out.
            RivalFlight copy = Launch(Flown(), Loop(new[] { 5000.0 }, Part(0, 100, 300), Part(300, 600, 300)));
            Assert.Equal(new[] { (5200.0, 5300.0, 5200.0), (5300.0, 5400.0, 5000.0) }, copy.OrbitSegments.Select(o => (o.startUT, o.endUT, o.epoch)));
            Assert.Equal(new[] { 4990.0, 5050, 5300, 5350, 5450 }, copy.PartEvents.Select(e => e.ut));
            Assert.Equal(new[] { 5000.0, 5100, 5200, 5400, 5500, 5600 }, copy.Points.Select(p => p.ut));
            Assert.False(copy.IsNotDrawnAt(5300));
            Assert.Equal(5600, copy.EndUT);
        }

        /// <summary>The parts of the station that a docked ship's recording has too are gone before the ship is first drawn, and what
        /// is placed among them later stays away.</summary>
        [Fact]
        public void PartsThatALaunchHides_AreGoneFromTheStart()
        {
            RivalFlight flown = Flown();
            flown.PartEvents.Add(new PartEvent { ut = 760, partPersistentId = 8, eventType = PartEventType.InventoryPartPlaced });
            flown.PartEvents.Add(new PartEvent { ut = 770, partPersistentId = 6, eventType = PartEventType.InventoryPartPlaced });
            StandingLoop loop = Loop(new[] { 5000.0 });
            LoopLaunches.AddHides(loop, new[] { "a", "of another way" }, new[] { 9u, 8u });
            RivalFlight copy = Launch(flown, loop);
            Assert.Equal(new[] { (4990.0, 8u), (4990.0, 9u) }, copy.PartEvents.TakeWhile(e => e.eventType == PartEventType.InventoryPartRemoved).Select(e => (e.ut, e.partPersistentId)));
            Assert.Equal(new[] { (4990.0, 7u), (5050.0, 7u), (5400.0, 7u), (5550.0, 7u), (5650.0, 7u), (5670.0, 6u) }, copy.PartEvents.Skip(2).Select(e => (e.ut, e.partPersistentId)));
            // The flight itself has the station.
            Assert.DoesNotContain(flown.PartEvents, e => e.eventType == PartEventType.InventoryPartRemoved);
            Assert.Equal(new[] { "a" }, loop.Hides.Single().RecordingIds);
        }

        [Fact]
        public void LapsFlownOnceMore_AreFlownBeforeTheDateGoesBack()
        {
            StandingLoop loop = Loop(new[] { 5000.0 }, Part(0, 100, 300), Part(300, 400, 1000, 5, orbit: 0), Part(1300, 400, 500));
            OrbitSegment own = Orbit(0, 0);
            own.orbitalFrameRotation = default(Quaternion);
            loop.Launches[0].Orbits.Add(own);
            RivalFlight copy = Launch(Flown(), loop);
            Assert.Equal(new[] { (5200.0, 5300.0), (5300.0, 6300.0), (6300.0, 6600.0) }, copy.OrbitSegments.Select(o => (o.startUT, o.endUT)));
            Assert.Equal((350 + 71 - 360.0, 5200.0), (copy.OrbitSegments[1].longitudeOfAscendingNode, copy.OrbitSegments[1].epoch));
            Assert.Equal(Tipped, copy.OrbitSegments[1].orbitalFrameRotation);
            // 500 is over the added laps' first turn too, and happens in the one that was flown.
            Assert.Equal(new[] { 4990.0, 5050, 6400, 6550, 6650 }, copy.PartEvents.Select(e => e.ut));
        }

        [Fact]
        public void AShipThatWaitsOnTheGround_StaysOverIt_AndNothingIsDrawnInAGap()
        {
            RivalFlight copy = Launch(Flown(), Loop(new[] { 5000.0 }, Part(0, 100, 100), Part(100, 200, 1000, 0, true), Part(1150, 200, 700)));
            TrackSection waits = copy.TrackSections[1];
            Assert.Equal((5100.0, 6100.0, ReferenceFrame.Absolute), (waits.startUT, waits.endUT, waits.referenceFrame));
            Assert.Equal(waits.frames[0].longitude, waits.frames[1].longitude);
            // Where it stood as the wait began, and as the turn says: 66 degrees on in space at 5100.
            Assert.Equal(0, Math.IEEERemainder(waits.frames[0].longitude + 360 * 5100 / Period - (-70 + 360 * 200 / Period) - 66, 360), 6);
            Assert.False(copy.IsNotDrawnAt(6099));
            Assert.True(copy.IsNotDrawnAt(6120));
            Assert.False(copy.IsNotDrawnAt(6151));
        }

        /// <summary>A quarter of a day on it is over other ground and at the same place in space, and it goes on the orbit that was
        /// told where another begins at the same date.</summary>
        [Fact]
        public void AShipThatHangsInSpace_GoesBackOverTheGround()
        {
            StandingLoopPart hangs = Part(200, 300, Period / 4, 0, true, 0);
            hangs.InSpace = true;
            StandingLoop loop = Loop(new[] { 5000.0 }, Part(0, 100, 200), hangs, Part(200 + Period / 4, 700, 200));
            loop.Launches[0].Orbits.Add(Orbit(0, 0));
            RivalFlight copy = Launch(Flown(), loop);
            TrackSection waits = copy.TrackSections[1];
            Assert.Equal((5200.0, 5200.0 + Period / 4, ReferenceFrame.Absolute), (waits.startUT, waits.endUT, waits.referenceFrame));
            Assert.InRange(waits.frames.Count, 1800, 1803);
            TrajectoryPoint first = waits.frames[0], last = waits.frames[waits.frames.Count - 1];
            Assert.Equal(-90.0, Math.IEEERemainder(last.longitude - first.longitude, 360.0), 6);
            Assert.All(waits.frames, f => Assert.Equal((first.latitude, first.altitude), (f.latitude, f.altitude)));
            string body;
            double latitude, longitude, altitude;
            Assert.True(TrajectoryMath.BoundaryFrame.TryOrbitSegmentBodyFixedAtUT(new List<OrbitSegment> { Orbit(200, 400) }, 300, name => RivalFlightFlattenTests.Body(name)?.Rotation,
                out body, out latitude, out longitude, out altitude));
            Assert.Equal(0, Math.IEEERemainder(first.longitude + 360 * 5200 / Period - (longitude + 360 * 300 / Period) - 66, 360), 6);
            Assert.Equal(altitude, first.altitude, 3);
        }

        /// <summary>However a row spreads its waits in space, with an orbit named or none, one launch has no more samples than the most.</summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ManyWaitsInSpace_ShareTheSamplesOfOneLaunch(bool namesOrbit)
        {
            StandingLoopPart[] waits = Enumerable.Range(0, 200).Select(i => Part(i * Period, 300, Period, 0, false, namesOrbit ? 0 : -1)).ToArray();
            for (int i = 0; i < waits.Length; i++)
                waits[i].InSpace = true;
            StandingLoop loop = Loop(new[] { 5000.0 }, waits);
            if (namesOrbit)
                loop.Launches[0].Orbits.Add(Orbit(0, 0));
            Assert.InRange(Launch(Flown(), loop).Points.Count, 7200, 7200 + 2 * waits.Length);
        }

        /// <summary>No flight of the fixtures leaves a station and goes on, so the way back to the ship's own path is seen here: it
        /// is on it from the date the row names, and gets there without a jump.</summary>
        [Fact]
        public void AShipThatLeavesAStation_IsBackOnItsOwnPath()
        {
            Vector3d placeOf(RivalFlight f, double ut)
            {
                List<TrajectoryPoint> frames = f.TrackSections.Last(s => s.startUT < ut).frames;
                int next = Math.Max(1, frames.FindIndex(p => p.ut >= ut));
                TrajectoryPoint a = frames[next - 1], b = frames[next];
                double t = (ut - a.ut) / (b.ut - a.ut);
                return TrajectoryMath.BoundaryFrame.BodyFixedCartesian(a.latitude + (b.latitude - a.latitude) * t, a.longitude + (b.longitude - a.longitude) * t,
                    a.altitude + (b.altitude - a.altitude) * t, 600000);
            }
            RivalFlight plain = Launch(Flown(), Loop(new[] { 5000.0 }, Part(0, 700, 200)));
            StandingLoopPart part = Part(0, 700, 160);
            part.Beside = 1;
            StandingLoop loop = Loop(new[] { 5000.0 }, part, Part(160, 860, 40));
            var beside = new StandingLoopBeside { LeavesFromUT = 850, LeavesUntilUT = 860 };
            beside.Places.Add(new StandingLoopPlace { RecordedUT = 700, Z = 50, RotationW = 1f });
            loop.LoopWays[0].Ships[0].Besides.Add(beside);
            // Over the ship's own place at 855.
            Vector3d over = placeOf(plain, 5155);
            double above = Math.Atan2(over.y, over.x) + TrajectoryMath.BoundaryFrame.RotationAngleDegAt(RivalFlightFlattenTests.Body("Kerbin").Value.Rotation, 5155) * Math.PI / 180;
            loop.Launches[0].Orbits.Add(new OrbitSegment { bodyName = "Kerbin", semiMajorAxis = over.magnitude + 1000, epoch = 5155, meanAnomalyAtEpoch = above });

            RivalFlight copy = Launch(Flown(), loop);
            Assert.False(copy.IsNotDrawnAt(5100));
            Assert.InRange((placeOf(copy, 5150) - placeOf(plain, 5150)).magnitude, 5000, 30000);
            foreach (double ut in new[] { 5160.0, 5170, 5199 })
                Assert.True((placeOf(copy, ut) - placeOf(plain, ut)).magnitude < 1.0, ut + ": " + (placeOf(copy, ut) - placeOf(plain, ut)).magnitude);
            // The station flies 2.4 km a second.
            for (double ut = 5001; ut < 5199; ut += 0.5)
                Assert.True((placeOf(copy, ut) - placeOf(copy, ut - 0.5)).magnitude < 3000, "it jumps at " + ut);
        }

        /// <summary>A ship that no coast brings to its station slides over to where it is moved with the station, half a degree further
        /// round here, or back from there: at each sample of its recording it has gone as far as the owner's game has it.</summary>
        [Theory]
        [InlineData(false, 0.0, 0.5 * 20.0 / 27.0, 0.5)]
        [InlineData(true, 0.5, 0.5 * 7.0 / 27.0, 0.0)]
        public void AShipThatSlides_GoesOverAsFarAsItHasSlid(bool back, double at700, double at800, double at900)
        {
            RivalFlight plain = Launch(Flown(), Loop(new[] { 5000.0 }, Part(0, 700, 200)));
            StandingLoopPart part = Part(0, 700, 200);
            part.Beside = 1;
            StandingLoop loop = Loop(new[] { 5000.0 }, part);
            var then = new OrbitSegment { bodyName = "Kerbin", semiMajorAxis = 700000, epoch = 700, meanAnomalyAtEpoch = 2.0 };
            OrbitSegment now = then;
            now.epoch = 5000;
            now.meanAnomalyAtEpoch += (66.0 + 0.5) * Math.PI / 180.0;
            loop.Launches[0].Orbits.Add(now);
            loop.LoopWays[0].Ships[0].Besides.Add(new StandingLoopBeside
            {
                Then = then, ComesFromUT = 1000, ComesUntilUT = 1001, SlidesFromUT = 720, SlidesUntilUT = 840, SlidesBack = back,
            });
            RivalFlight copy = Launch(Flown(), loop);
            double further(double ut)
            {
                TrajectoryPoint on(RivalFlight f) => f.TrackSections.SelectMany(s => s.frames).First(p => Math.Abs(p.ut - ut) < 0.001);
                Assert.Equal(on(plain).altitude, on(copy).altitude, 0);
                return on(copy).longitude - on(plain).longitude;
            }
            Assert.Equal(at700, further(5000), 4);
            Assert.Equal(at800, further(5100), 4);
            Assert.Equal(at900, further(5200), 4);
        }

        // ------------------------------------------------------------------ faster and slower

        // In space, from the samples of the scenes where there are some, else from the orbit.
        private static Vector3d SceneAt(RivalFlight copy, double ut)
        {
            TrajectoryMath.BoundaryFrame.BodyRotation body = RivalFlightFlattenTests.Body("Kerbin").Value.Rotation;
            TrackSection section = copy.TrackSections.LastOrDefault(s => s.startUT <= ut);
            List<TrajectoryPoint> frames = section.frames;
            if (!(frames?.Count > 1) || section.checkpoints?.Count > 0 || section.endUT < ut)
                return OnOrbit(copy.OrbitSegments.Last(o => o.startUT <= ut), ut);
            int next = Math.Max(1, frames.FindIndex(p => p.ut >= ut));
            Vector3d of(TrajectoryPoint p) => TrajectoryMath.BoundaryFrame.BodyFixedCartesian(p.latitude, p.longitude + TrajectoryMath.BoundaryFrame.RotationAngleDegAt(body, ut), p.altitude, body.Radius);
            double t = (ut - frames[next - 1].ut) / (frames[next].ut - frames[next - 1].ut);
            return of(frames[next - 1]) + (of(frames[next]) - of(frames[next - 1])) * t;
        }

        private static StandingLoop Hurried(params double[] v)
        {
            StandingLoop loop = Loop(new[] { 5000.0 });
            loop.Launches[0].Hurries.Add("a", Enumerable.Range(0, v.Length / 3).Select(i => new StationHurry { Seconds = v[3 * i], FromUT = v[3 * i + 1], UntilUT = v[3 * i + 2] }).ToList());
            return loop;
        }

        /// <summary>The ship is at each date where it would be at the date of its own clock, in the scene to a metre and on the map
        /// to an eighth of a second; what happens to its parts happens by that clock too. Its orbit may have samples that are not
        /// what the scenes draw.</summary>
        [Theory]
        [InlineData(-20.0, false)]
        [InlineData(20.0, false)]
        [InlineData(-20.0, true)]
        public void AShipThatHurries_IsWhereItsClockHasIt(double seconds, bool withOffSamples)
        {
            RivalFlight flown = Flown();
            if (withOffSamples)
            {
                int at = flown.TrackSections.FindIndex(s => s.checkpoints?.Count > 0);
                TrackSection orbit = flown.TrackSections[at];
                orbit.frames = new List<TrajectoryPoint> { At(300, 20, 300000), At(700, 80, 300000) };
                flown.TrackSections[at] = orbit;
            }
            StandingLoop loop = Hurried(seconds, 5250, 5400, -seconds, 5560, 5680);
            List<StationHurry> hurries = loop.Launches[0].HurriesOf("a");
            RivalFlight plain = Launch(Flown(), Loop(new[] { 5000.0 })), copy = Launch(flown, loop);
            IsInOrder(copy);
            double worst = 0.0, worstOnMap = 0.0;
            for (double ut = 5201.3; ut < 5799; ut += 1.7)
            {
                Assert.False(copy.IsNotDrawnAt(ut), "not drawn at " + ut);
                double clock = ut + StationHurry.At(hurries, ut);
                Vector3d owns = SceneAt(plain, clock);
                worst = Math.Max(worst, (SceneAt(copy, ut) - owns).magnitude);
                Vector3d map = InSpaceAt(copy, ut, out bool isOnOrbit);
                Assert.Equal(clock > 5200 && clock < 5600, isOnOrbit);
                // A sample is the one before the date there.
                if (isOnOrbit)
                    worstOnMap = Math.Max(worstOnMap, (map - owns).magnitude);
            }
            Assert.True(worst < 5.0, worst + " m in the scene");
            Assert.True(worstOnMap < 0.13 * 2400, worstOnMap + " m on the map");
            Assert.Equal(5800, copy.EndUT, 3);
            Assert.Equal(plain.PartEvents.Select(e => Math.Round(StationHurry.WhenAt(hurries, e.ut), 3)), copy.PartEvents.Select(e => Math.Round(e.ut, 3)));
        }

        /// <summary>A launch that ends behind its clock ends later.</summary>
        [Fact]
        public void AShipThatStaysBehind_EndsLater()
        {
            StandingLoop loop = Hurried(-20, 5250, 5400);
            Assert.Equal(5820, Launch(Flown(), loop).EndUT, 3);
            Assert.Equal(5820, Ship(Flown(), loop).At(5000).EndUT, 3);
        }

        /// <summary>However long it coasts, the ship is on its orbit until it hurries, and by its clock from then on.</summary>
        [Theory]
        [InlineData(6000.0, 0.0)]
        [InlineData(1080000.0, 0.0)]
        // Once round, by its low point.
        [InlineData(0.0, 0.66)]
        public void ALongCoastWithAHurry_IsAsExact(double lasts, double eccentricity)
        {
            OrbitSegment orbit = Orbit(100, 100 + lasts);
            double from = lasts - 2000, until = lasts - 10;
            if (eccentricity > 0.0)
            {
                orbit.semiMajorAxis = 2000000;
                orbit.eccentricity = eccentricity;
                lasts = 2.0 * Math.PI * Math.Sqrt(8e18 / RivalFlightFlattenTests.Body("Kerbin").Value.Rotation.GravParameter);
                orbit.epoch = 5000 + 0.5 * lasts;
                orbit.meanAnomalyAtEpoch = 0;
                from = 0;
                until = lasts - 10;
            }
            StandingLoop Coast(bool hurries)
            {
                StandingLoop loop = Loop(new[] { 5000.0 }, Part(0, 100, lasts, orbit: 0));
                OrbitSegment own = orbit;
                own.epoch -= eccentricity > 0.0 ? 4900 : 0;
                loop.Launches[0].Orbits.Add(own);
                if (hurries)
                    loop.Launches[0].Hurries.Add("a", new List<StationHurry> { new StationHurry { Seconds = 2, FromUT = 5000 + from, UntilUT = 5000 + until } });
                return loop;
            }
            StandingLoop hurried = Coast(true);
            RivalFlight plain = Launch(Flown(), Coast(false)), copy = Launch(Flown(), hurried);
            double worst = 0.0;
            for (double ut = 5000.5; ut < 5000 + lasts - 3; ut += lasts / 7777.7)
                worst = Math.Max(worst, (SceneAt(copy, ut) - SceneAt(plain, ut + StationHurry.At(hurried.Launches[0].HurriesOf("a"), ut))).magnitude);
            Assert.True(worst < 2.0, worst + " m");
            Assert.InRange(copy.Points.Count, 100, 9000);
        }

        /// <summary>A ship that begins to go round its orbit beside its station is as far off it then, on it at the end of the wait, and
        /// half way over in the middle. What it flies after that is joined to nothing.</summary>
        [Fact]
        public void AShipThatBeginsToCircleBesideItsStation_MovesOverToItsOrbit()
        {
            StandingLoop loop = Loop(new[] { 5000.0 }, Part(0, 100, 1000, orbit: 0), Part(1000, 1100, 500, orbit: 0));
            loop.Launches[0].Orbits.Add(Orbit(100, 1600));
            RivalFlight plain = Launch(Flown(), loop);
            loop.Launches[0].Asides.Add("a", new ShipAside { FromUT = 5000, UntilUT = 6000, Offset = new Vector3d(30, -400, 5) });
            RivalFlight copy = Launch(Flown(), loop);
            OrbitPointJoin Of(RivalFlight flight, int orbit)
            {
                Assert.True(OrbitPointJoin.TryBuild(flight.OrbitSegments[orbit], new OrbitJoinRequest { Rec = flight }, RivalFlightFlattenTests.Body, out OrbitPointJoin made));
                return made;
            }
            Assert.Equal(5000.0, copy.OrbitSegments[0].startUT);
            Assert.Equal(6000.0, copy.OrbitSegments[1].startUT);
            OrbitPointJoin join = Of(copy, 0);
            foreach ((double ut, double share) in new[] { (5000.0, 1.0), (5250.0, 1.0 - StationHurry.Eased(0.25)), (5500.0, 0.5), (6000.0, 0.0) })
                Assert.InRange((join.OffsetAt(ut) - new Vector3d(30, -400, 5) * share).magnitude, 0.0, 1e-9);
            Assert.False(Of(copy, 1).Eases);
            Assert.False(Of(plain, 0).Eases);
        }

        /// <summary>A file can name many parts and orbits that all hurry for long: what is written of them has an end.</summary>
        [Theory]
        [InlineData(0, 200)]
        [InlineData(1000, 1)]
        [InlineData(1000, 200)]
        public void ALaunchThatHurriesEverywhere_IsCutShort(int orbits, int parts)
        {
            List<TrajectoryPoint> Samples() => new List<TrajectoryPoint> { At(100, -74, 70), At(50000, 0, 20000), At(100100, 60, 80000) };
            var flown = new RivalFlight(new RivalFlightHeader
            {
                PlayerId = "ana", RecordingId = "a", VesselName = "Ship", StartUT = 100, EndUT = 100100, Playable = true, TerminalStateValue = TerminalState.Orbiting, TerrainHeightAtEnd = double.NaN,
            });
            Assert.True(flown.AttachPayload(new RivalFlightPayload
            {
                Points = Samples(), OrbitSegments = Enumerable.Range(0, orbits).Select(i => Orbit(100 + i * 0.001, 100100)).ToList(),
                TrackSections = orbits > 0 ? new List<TrackSection>() : new List<TrackSection> { new TrackSection { referenceFrame = ReferenceFrame.Absolute, startUT = 100, endUT = 100100, frames = Samples() } },
                PartEvents = new List<PartEvent>(), NotDrawnWindows = new List<RivalUtWindow>(),
            }, RivalFlightFlattenTests.Body, out string reason), reason);
            StandingLoop loop = Loop(new[] { 5000.0 }, Enumerable.Range(0, parts).Select(i => Part(i * 100000.0, 100, 100000)).ToArray());
            loop.Launches[0].Hurries.Add("a", Enumerable.Range(0, StandingCodec.MaxLoopHurries)
                .Select(i => new StationHurry { Seconds = i % 2 == 0 ? 1000 : -1000, FromUT = 5000 + i * parts * 2500.0, UntilUT = 5000 + (i + 1) * parts * 2500.0 }).ToList());

            RivalFlight copy = Launch(flown, loop);
            Assert.InRange(copy.Points.Count + copy.TrackSections.Sum(s => s.frames?.Count ?? 0) + copy.OrbitSegments.Count, 1000, 120000);
        }

        // ------------------------------------------------------------------ docked for long

        private const double DockedFor = 40.0 * 86400.0;

        // On the way from 5000 on, docked from 5100, and off again.
        private static StandingLoop LongStay(double dockedFor = DockedFor)
        {
            StandingLoopPart docked = Part(100, 200, dockedFor, 0, true);
            docked.Beside = 1;
            StandingLoop loop = Loop(new[] { 5000.0 }, Part(0, 100, 100), docked, Part(100 + dockedFor, 200, 700));
            var beside = new StandingLoopBeside();
            beside.Places.Add(new StandingLoopPlace { RecordedUT = 200, X = 3, Y = -4, Z = 12, RotationW = 1f });
            loop.LoopWays[0].Ships[0].Besides.Add(beside);
            loop.Launches[0].Orbits.Add(new OrbitSegment { bodyName = "Kerbin", semiMajorAxis = 750000, eccentricity = 0.02, inclination = 11, epoch = 5000 });
            return loop;
        }

        // In space, by the orbit it is on or between two samples: as the map and the scene find it.
        private static Vector3d InSpaceAt(RivalFlight copy, double ut, out bool isOnOrbit)
        {
            int sample = -1;
            RivalMapPlace place = RivalMapPresence.Decide(copy, ut, true, ref sample);
            isOnOrbit = place.PlaceKind == RivalMapKind.Orbit;
            UnrecordedCoastBridge.BridgeBody body = RivalFlightFlattenTests.Body("Kerbin").Value;
            if (isOnOrbit)
                return OnOrbit(place.Segment, ut);
            Assert.Equal(RivalMapKind.Sample, place.PlaceKind);
            return TrajectoryMath.BoundaryFrame.BodyFixedCartesian(place.Sample.latitude,
                place.Sample.longitude + TrajectoryMath.BoundaryFrame.RotationAngleDegAt(body.Rotation, ut), place.Sample.altitude, body.Rotation.Radius);
        }

        private static Vector3d StationOf(StandingLoop loop, double ut) => OnOrbit(loop.Launches[0].Orbits[0], ut);

        private static Vector3d OnOrbit(OrbitSegment orbit, double ut)
        {
            Assert.True(BallisticExtrapolator.TwoBodyOrbit.TryCreateFromSegmentStoredFrame(orbit, RivalFlightFlattenTests.Body("Kerbin").Value.Rotation.GravParameter, out BallisticExtrapolator.TwoBodyOrbit on));
            return on.GetPositionAtUT(ut);
        }

        private static void IsInOrder(RivalFlight copy)
        {
            for (int i = 1; i < copy.Points.Count; i++)
                Assert.True(copy.Points[i].ut > copy.Points[i - 1].ut, "samples at " + copy.Points[i].ut);
            for (int i = 1; i < copy.TrackSections.Count; i++)
                Assert.True(copy.TrackSections[i].startUT >= copy.TrackSections[i - 1].endUT, "sections at " + copy.TrackSections[i].startUT);
            for (int i = 1; i < copy.OrbitSegments.Count; i++)
                Assert.True(copy.OrbitSegments[i].startUT >= copy.OrbitSegments[i - 1].endUT, "orbits at " + copy.OrbitSegments[i].startUT);
        }

        [Fact]
        public void DockedForWeeks_TheShipIsAtItsPlaceBesideTheStation_AtEveryDateThatIsShown()
        {
            StandingLoop loop = LongStay();
            RivalFlight copy = Launch(Flown(), loop);
            List<TrajectoryPoint> points = copy.Points;
            List<OrbitSegment> orbits = copy.OrbitSegments;
            // Nearly the first and the last instant (this ship is recorded far from the station, so it jumps there), on through the end of what is written, far ahead and back again.
            double off = 5100 + DockedFor;
            foreach (double ut in new[] { 5101.0, 5400, 5700, 6000, 9000, 9001, 2000000, 2000300, 7000, off - 200, off - 1, off - 0.001 })
            {
                copy.KeepNear(ut, 0.02);
                Assert.False(copy.KeepNear(ut, 0.02), "written twice for " + ut);
                Vector3d at = InSpaceAt(copy, ut, out bool isOnOrbit);
                Assert.False(isOnOrbit, "no samples at " + ut);
                Assert.True(Math.Abs((at - StationOf(loop, ut)).magnitude - 13.0) < 0.1, (at - StationOf(loop, ut)).magnitude + " m from the station at " + ut);
                Assert.False(copy.IsNotDrawnAt(ut));
                IsInOrder(copy);
                Assert.InRange(copy.Points.Count, RivalFlight.NearSamples / 10, RivalFlight.NearSamples * 11 / 10);
                Assert.InRange(copy.TrackSections.Count, 5, 5 + 1);
            }
            Assert.Same(points, copy.Points);
            Assert.Same(orbits, copy.OrbitSegments);
            Assert.False(copy.KeepNear(5050, 0.02));
            Assert.False(copy.KeepNear(off + 1, 0.02));
            // Before it docks, and once.
            Assert.True(copy.KeepNear(5080, 0.02));
            Assert.False(copy.KeepNear(5081, 0.02));
            Assert.False(copy.KeepNear(5200, 0.02));
        }

        /// <summary>A station that was left on an orbit is drawn moved onto its last samples (<see cref="OrbitPointJoin"/>), so the
        /// ship docked with it is moved as far.</summary>
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void DockedWithAStationHeLeft_TheShipIsBesideThePlaceItIsDrawnAt(bool opened)
        {
            StandingLoop loop = LongStay(100);
            loop.LoopWays[0].Ships[0].Besides[0].RecordingId = "station";
            OrbitSegment on = loop.Launches[0].Orbits[0];
            var station = new RivalFlight(new RivalFlightHeader
            {
                PlayerId = "ana", RecordingId = "station", VesselName = "Station", StartUT = 1000, EndUT = 1100, Playable = true,
                TerminalStateValue = TerminalState.Orbiting, TerrainHeightAtEnd = double.NaN, LeftoverUntilUT = 1e7,
                TerminalOrbitBody = on.bodyName, TerminalOrbitSemiMajorAxis = on.semiMajorAxis, TerminalOrbitEccentricity = on.eccentricity,
                TerminalOrbitInclination = on.inclination, TerminalOrbitEpoch = on.epoch,
            });
            var moved = new Vector3d(12, 0, 0);
            TrajectoryPoint sample(double ut)
            {
                Vector3d at = OnOrbit(on, ut), speed = OnOrbit(on, ut + 0.5) - OnOrbit(on, ut - 0.5);
                Assert.True(TrajectoryMath.BoundaryFrame.TryStoredFrameToBodyFixed(at + OrbitPointJoin.ToFrame(moved, at, speed),
                    RivalFlightFlattenTests.Body("Kerbin").Value.Rotation, ut, out double lat, out double lon, out double alt));
                return new TrajectoryPoint { ut = ut, bodyName = "Kerbin", latitude = lat, longitude = lon, altitude = alt, rotation = Tipped, recordedGroundClearance = double.NaN };
            }
            List<TrajectoryPoint> samples = Enumerable.Range(0, 11).Select(i => sample(1000 + 10 * i)).ToList();
            if (opened)
                Assert.True(station.AttachPayload(new RivalFlightPayload
                {
                    Points = samples,
                    TrackSections = new List<TrackSection> { new TrackSection { referenceFrame = ReferenceFrame.Absolute, startUT = 1000, endUT = 1100, frames = samples.ToList(), checkpoints = new List<OrbitSegment>() } },
                }, RivalFlightFlattenTests.Body, out string reason), reason);

            RivalFlight copy = Flown().MovedCopy(Ship(Flown(), loop).At(5000).Move, RivalFlightFlattenTests.Body, null, 0, (player, id) => player == "ana" && id == "station" ? station : null);
            foreach (double ut in new[] { 5101.0, 5150, 5199 })
            {
                Vector3d ship = InSpaceAt(copy, ut, out bool isOnOrbit), stored = OnOrbit(on, ut), speed = OnOrbit(on, ut + 0.5) - OnOrbit(on, ut - 0.5);
                Assert.False(isOnOrbit);
                Vector3d drawn = opened ? stored + OrbitPointJoin.ToFrame(moved, stored, speed) : stored;
                Assert.InRange((ship - drawn).magnitude, 12.9, 13.1);
            }
        }

        /// <summary>What is told of a launch counts its flight beside a station alone, so stays take nothing from that, however
        /// many there are.</summary>
        [Theory]
        [InlineData(1, 900, 3100)]
        [InlineData(3, 900, 1500)]
        [InlineData(20, 900, 3100)]
        [InlineData(1, 5000, 3100)]
        public void AfterItsStays_AShipThatFliesBesideAStation_IsThere(int stays, double dockedFor, double beside)
        {
            StandingLoop loop = LongStay();
            List<StandingLoopPart> parts = loop.LoopWays[0].Ships[0].Parts;
            StandingLoopPart docked = parts[1];
            parts.Clear();
            docked.Seconds = dockedFor;
            for (int i = 0; i < stays; i++, docked.AfterSeconds += dockedFor)
                parts.Add(docked);
            StandingLoopPart flies = docked;
            flies.Stands = false;
            flies.Seconds = beside;
            parts.Add(flies);
            var side = new LaunchSide { StationOrbit = loop.Launches[0].Orbits[0] };
            var stretches = parts.Select(p => new LaunchStretch { AtStation = side, Stands = p.Stands, RecordedUT = p.RecordedUT, Seconds = p.Seconds }).ToList();
            Assert.True(LaunchStretchReader.BesideSamples(stretches, name => RivalFlightFlattenTests.Body(name).Value.Rotation.GravParameter) <= 0.9 * LoopStationAnchor.MostBesideSamples);

            RivalFlight copy = Launch(Flown(), loop);
            for (double ut = copy.StartUT + 1; ut < copy.EndUT; ut += 97)
            {
                copy.KeepNear(ut, 0.02);
                Assert.False(copy.IsNotDrawnAt(ut), "gone at " + ut);
                double off = (InSpaceAt(copy, ut, out bool isOnOrbit) - StationOf(loop, ut)).magnitude;
                Assert.True(!isOnOrbit && Math.Abs(off - 13.0) < 0.1, off + " m from the station at " + ut);
            }
            IsInOrder(copy);
            Assert.InRange(copy.Points.Count, 1, LoopStationAnchor.MostBesideSamples + RivalFlight.MostStaySamples + stays * (RivalFlight.NearSamples + 2));
        }

        [Fact]
        public void WithAFastClock_TheShipIsOnTheStationsOrbit_AndNothingIsWritten()
        {
            StandingLoop loop = LongStay();
            RivalFlight copy = Launch(Flown(), loop);
            int samples = copy.Points.Count;
            for (double ut = 5100; ut < 5100 + DockedFor; ut += 2000)
            {
                Assert.False(copy.KeepNear(ut, 2000));
                Vector3d at = InSpaceAt(copy, ut, out bool isOnOrbit);
                Assert.True(isOnOrbit);
                Assert.True((at - StationOf(loop, ut)).magnitude < 0.01);
            }
            Assert.Equal(samples, copy.Points.Count);
            Assert.Single(copy.OrbitSegments, o => o.semiMajorAxis == 750000);
        }

        /// <summary>One that is short enough is written whole, once.</summary>
        [Theory]
        [InlineData(300, false)]
        [InlineData(3000, true)]
        public void AShortStay_IsWrittenAtOnce(double dockedFor, bool isLong)
        {
            RivalFlight copy = Launch(Flown(), LongStay(dockedFor));
            InSpaceAt(copy, 5250, out bool isOnOrbit);
            Assert.Equal(isLong, isOnOrbit);
            Assert.Equal(isLong, copy.KeepNear(5250, 0.02));
        }

        [Fact]
        public void InTheScene_AShipDockedForWeeks_HasItsSamplesAsTheClockGoesOn()
        {
            StandingLoop loop = LongStay();
            RivalLoopShip ship = Ship(Flown(), loop);
            var places = new RivalPlaces(RivalStore.ForTesting("ana", new StandingLook { DisplayName = "Ana", Look = 1 }, new[] { ship.AsFlown }, loops: new[] { ship }),
                RivalFlightFlattenTests.Body);
            int replaced = 0, written = 0;
            double had = double.NaN;
            for (double ut = 8000; ut < 11000; ut += 0.5)
            {
                places.Tick(ut, 60, (slot, before) => replaced++);
                InSpaceAt(places.Flights[1], ut, out bool isOnOrbit);
                Assert.False(isOnOrbit, "no samples at " + ut);
                double from = places.Flights[1].TrackSections.Find(s => s.startUT <= ut && s.endUT > ut).startUT;
                written += from != had ? 1 : 0;
                had = from;
            }
            Assert.Equal(0, replaced);
            Assert.InRange(written, 3, 15);
            // A jump: the orbit in its first frame, the samples in the next.
            places.Tick(3000000, 60, (slot, before) => replaced++);
            InSpaceAt(places.Flights[1], 3000000, out bool first);
            places.Tick(3000000.02, 60, (slot, before) => replaced++);
            InSpaceAt(places.Flights[1], 3000000.02, out bool second);
            Assert.Equal((true, false, 0), (first, second, replaced));
        }

        [Fact]
        public void EachShipThatFliesTheLoopAtOnce_HasAnIdOfItsOwn()
        {
            RivalMove move = Ship(Flown(), Loop(new[] { 5000.0 })).At(5000).Move;
            Assert.Equal("a/ana/again", Flown().MovedCopy(move, RivalFlightFlattenTests.Body).RecordingId);
            Assert.Equal("a/ana/again2", Flown().MovedCopy(move, RivalFlightFlattenTests.Body, null, 2).RecordingId);
        }

        [Fact]
        public void PartsThatTouchToAThousandth_LeaveNoGap_AndDoNotOverlap()
        {
            RivalFlight copy = Launch(Flown(), Loop(new[] { 5000.0 }, Part(0, 100, 300.0015), Part(300, 400, 100), Part(400.0015, 500.0015, 399.9985)));
            Assert.Equal(1, new[] { 5110.5, 5299.9999, 5300.0008, 5300.002, 5400.0007, 5400.002 }.Count(copy.IsNotDrawnAt)); // the flight's own window
            for (int i = 1; i < copy.OrbitSegments.Count; i++)
                Assert.True(copy.OrbitSegments[i].startUT >= copy.OrbitSegments[i - 1].endUT);
            for (int i = 1; i < copy.Points.Count; i++)
                Assert.True(copy.Points[i].ut > copy.Points[i - 1].ut);
        }

        // ------------------------------------------------------------------ the end

        [Fact]
        public void AShipThatIsToldPastItsEnd_StandsWhereItWasLeft()
        {
            RivalFlight copy = Launch(Flown(), Loop(new[] { 5000.0 }, Part(0, 100, 2000)));
            int sample = -1;
            RivalMapPlace end = RivalMapPresence.Decide(copy, 5800, true, ref sample), late = RivalMapPresence.Decide(copy, 6999, true, ref sample);
            Assert.Equal((RivalMapKind.Sample, end.Sample.longitude, 60.0), (late.PlaceKind, late.Sample.longitude, late.Sample.altitude));
            Assert.Equal(7000, copy.EndUT);
        }

        [Fact]
        public void AShipThatIsLost_HasItsEnding_OnlyWhereTheLaunchGetsThere()
        {
            RivalFlight lost = Flown(TerminalState.Destroyed);
            Assert.Equal(double.PositiveInfinity, Ship(lost, Loop(new[] { 5000.0 })).At(0).Move.ShownUntilUT);
            Assert.Equal(5500, Ship(lost, Loop(new[] { 5000.0 }, Part(0, 100, 500))).At(0).Move.ShownUntilUT);
            StandingLoop stopped = Loop(new[] { 5000.0 });
            stopped.UntilUT = 5400;
            Assert.Equal(5400, Ship(lost, stopped).At(0).Move.ShownUntilUT);
        }

        /// <summary>A made-up standing that shows the whole of a flight two hundred times cannot fill the memory.</summary>
        [Fact]
        public void AFlightToldFarTooOften_IsShownInPart()
        {
            RivalFlight flown = Flown();
            // A flight with as many samples as a long one has.
            for (int i = 1; i <= 20000; i++)
                flown.Points.Add(At(900 + i * 0.001, 5, 60));
            RivalFlight copy = Launch(flown, Loop(new[] { 5000.0 }, Enumerable.Range(0, 200).Select(i => Part(i * 820, 100, 820)).ToArray()));
            Assert.InRange(copy.Points.Count, 20000, 200000);
            Assert.False(copy.IsNotDrawnAt(5100));
            Assert.True(copy.IsNotDrawnAt(5000 + 199 * 820 + 100));
            Assert.Single(logLines, l => l.Contains("[WARN][RivalLane] launch is shown in part only: player=ana rec=a parts=200"));
        }

        [Fact]
        public void BeforeItsFileIsOpen_ACopyHasItsDates()
        {
            RivalFlight copy = Launch(Flown(opened: false), Loop(new[] { 5000.0 }));
            Assert.False(copy.HasPayload);
            Assert.Equal((5000.0, 5800.0), (copy.StartUT, copy.EndUT));
        }
    }
}
