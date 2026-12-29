using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Reaim;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// A looped or route ship is drawn all through its flight (owner ruling 2026-12-26): what it is drawn from where nobody
    /// recorded it, when, and that nothing of it reaches the recording. The two bodies are made up: Home, and Moon standing
    /// in one place beside it.
    /// </summary>
    [Collection("Sequential")]
    public class LoopTailsTests : IDisposable
    {
        private const double HomeMu = 3.5316e12, HomeRadius = 600000.0, MoonMu = 6.5138398e10, MoonRadius = 200000.0;
        private readonly List<string> logLines = new List<string>();

        public LoopTailsTests()
        {
            Reset();
            MissionLoopUnitBuilder.SuppressLogging = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            LoopTails.BodiesForTesting = Bodies;
            CoastBridgePlayback.BridgeBodiesForTesting = name => name != "Home" ? (UnrecordedCoastBridge.BridgeBody?)null
                : new UnrecordedCoastBridge.BridgeBody
                {
                    Rotation = new TrajectoryMath.BoundaryFrame.BodyRotation
                    {
                        BodyName = "Home", Radius = HomeRadius, GravParameter = HomeMu, RotationPeriod = 21600.0,
                    },
                };
        }

        public void Dispose() => Reset();

        private static void Reset()
        {
            LoopTails.BodiesForTesting = null;
            CoastBridgePlayback.BridgeBodiesForTesting = null;
            LoopTails.Forget();
            PlaybackRows.Clear();
            ParsekLog.ResetTestOverrides();
            RecordingStore.ResetForTesting();
            MissionLoopUnitBuilder.SuppressLogging = false;
        }

        private static Dictionary<string, ExtrapolationBody> Bodies() => new Dictionary<string, ExtrapolationBody>
        {
            ["Home"] = new ExtrapolationBody { Name = "Home", GravitationalParameter = HomeMu, Radius = HomeRadius },
            ["Moon"] = new ExtrapolationBody
            {
                Name = "Moon", ParentBodyName = "Home", GravitationalParameter = MoonMu, Radius = MoonRadius, SphereOfInfluence = 2429559.0,
                ParentFrameState = (double ut, out Vector3d position, out Vector3d velocity) =>
                {
                    position = new Vector3d(-12000000.0, 0.0, 0.0);
                    velocity = Vector3d.zero;
                },
            },
        };

        private static OrbitSegment Orbit(double start, double end, double sma = 700000.0, double ecc = 0.0, double meanAnomaly = 0.0)
            => new OrbitSegment
            {
                bodyName = "Home", startUT = start, endUT = end, epoch = start,
                semiMajorAxis = sma, eccentricity = ecc, meanAnomalyAtEpoch = meanAnomaly,
            };

        private static Recording Piece(string id, double start, double end, TerminalState? terminal = null, OrbitSegment? orbit = null)
        {
            var rec = new Recording
            {
                RecordingId = id, VesselName = "Ship " + id, ChainId = "C", ChainIndex = (int)start,
                ExplicitStartUT = start, ExplicitEndUT = end, TerminalStateValue = terminal,
            };
            if (orbit.HasValue)
                rec.OrbitSegments.Add(orbit.Value);
            return rec;
        }

        private static Recording OnTheGround(string id, double start, double end, TerminalState? terminal = TerminalState.Landed)
        {
            Recording rec = Piece(id, start, end, terminal);
            var frames = new List<TrajectoryPoint> { Ground(start, 1.0), Ground(end, 2.0) };
            rec.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.SurfaceStationary, referenceFrame = ReferenceFrame.Absolute,
                startUT = start, endUT = end, frames = frames, checkpoints = new List<OrbitSegment>(),
            });
            rec.Points.AddRange(frames);
            return rec;
        }

        private static TrajectoryPoint Ground(double ut, double longitude) => new TrajectoryPoint
        {
            ut = ut, bodyName = "Home", latitude = 0.5, longitude = longitude, altitude = 70.0,
            rotation = Quaternion.identity, velocity = new Vector3(3f, 0f, 0f), recordedGroundClearance = double.NaN,
        };

        // ---- what it is drawn from

        [Fact]
        public void AShipLeftOnAnOrbit_GoesOnRoundIt()
        {
            Recording rec = Piece("a", 100.0, 200.0, TerminalState.Orbiting, Orbit(100.0, 200.0));
            Recording view = LoopTails.Of(rec, 9000.0, null, out string how);

            OrbitSegment tail = Assert.Single(view.Tail.Orbits);
            Assert.True(tail.isPredicted);
            Assert.Equal(("Home", 200.0, 9000.0), (tail.bodyName, tail.startUT, tail.endUT));
            Assert.Equal(700000.0, tail.semiMajorAxis, 0);
            Assert.Equal(2, view.OrbitSegments.Count);
            Assert.Empty(view.TrackSections);
            Assert.Same(view.Tail, DrawnTail.In(view.OrbitSegments));
            Assert.Same(rec.OrbitSegments, DrawnTail.RecordedOnly(view.OrbitSegments));
        }

        [Fact]
        public void NothingOfATail_ReachesTheRecording()
        {
            Recording rec = Piece("a", 100.0, 200.0, TerminalState.Orbiting, Orbit(100.0, 200.0));
            Recording ground = OnTheGround("g", 100.0, 200.0);
            Recording view = LoopTails.Of(rec, 9000.0, null, out _), standing = LoopTails.Of(ground, 9000.0, null, out _);

            Assert.Same(rec, view.Flown);
            Assert.Same(ground, standing.Flown);
            Assert.Same(rec, rec.Flown);
            Assert.Single(rec.OrbitSegments);
            Assert.Null(rec.Tail);
            Assert.Null(DrawnTail.In(rec.OrbitSegments));
            Assert.Single(ground.TrackSections);
            Assert.Equal(2, ground.Points.Count);
        }

        [Fact]
        public void AShipOnTheGround_Stands()
        {
            Recording view = LoopTails.Of(OnTheGround("g", 100.0, 200.0), 9000.0, null, out string how);

            Assert.Equal("stands", how);
            Assert.Empty(view.Tail.Orbits);
            TrackSection s = view.TrackSections.Last();
            Assert.Equal((200.0, 9000.0, ReferenceFrame.Absolute), (s.startUT, s.endUT, s.referenceFrame));
            Assert.All(s.frames, p => Assert.Equal((2.0, 70.0, 0f), (p.longitude, p.altitude, p.velocity.x)));
        }

        // catches: a ship drawn through the ground where its next recording finds it landed.
        [Fact]
        public void AShipThatComesDown_StandsWhereItsNextRecordingFindsIt()
        {
            // The lowest point is 100 km under the ground.
            Recording rec = Piece("a", 100.0, 200.0, TerminalState.SubOrbital, Orbit(100.0, 200.0, 600000.0, 1.0 / 6.0, 3.0));
            Recording view = LoopTails.Of(rec, 9000.0, OnTheGround("b", 9000.0, 9500.0), out string how);

            OrbitSegment fall = Assert.Single(view.Tail.Orbits);
            Assert.InRange(fall.endUT, 201.0, 3000.0);
            TrackSection stand = Assert.Single(view.TrackSections);
            Assert.Equal((fall.endUT, 9000.0), (stand.startUT, stand.endUT));
            Assert.Equal(1.0, stand.frames[0].longitude);
            Assert.EndsWith("then stands", how);
        }

        [Fact]
        public void AShipThatComesDown_AndIsNeverFoundAgain_StandsWhereItCameDown()
        {
            Recording rec = Piece("a", 100.0, 200.0, TerminalState.SubOrbital, Orbit(100.0, 200.0, 600000.0, 1.0 / 6.0, 3.0));
            Recording view = LoopTails.Of(rec, 9000.0, null, out string how);

            OrbitSegment fall = Assert.Single(view.Tail.Orbits);
            TrackSection stand = Assert.Single(view.TrackSections);
            Assert.Equal((fall.endUT, 9000.0), (stand.startUT, stand.endUT));
            Assert.Equal("Home", stand.frames[0].bodyName);
            Assert.InRange(stand.frames[0].altitude, -100.0, 100.0);
            Assert.Equal(stand.frames[0].longitude, stand.frames[1].longitude);
            Assert.True(double.IsNaN(stand.frames[0].recordedGroundClearance));
            Assert.EndsWith("then stands", how);
        }

        [Fact]
        public void WhatIsDrawnPastTheEnd_CountsNoBodyAsStoodOn()
        {
            Recording rec = Piece("a", 100.0, 200.0, TerminalState.SubOrbital, Orbit(100.0, 200.0, 600000.0, 1.0 / 6.0, 3.0));
            Recording view = LoopTails.Of(rec, 9000.0, null, out _);

            Assert.Same(rec, LoopTurnBackBodies.Unwrap(view));
            Assert.Same(rec, LoopTurnBackBodies.Unwrap(rec));
        }

        [Fact]
        public void AShipThatReachesAMoon_GoesOnRoundTheMoon()
        {
            Recording rec = Piece("a", 100.0, 200.0, TerminalState.Orbiting, Orbit(100.0, 200.0, 6400000.0, 0.890625));
            Recording view = LoopTails.Of(rec, 40000.0, null, out _);

            Assert.True(view.Tail.Orbits.Count >= 2, view.Tail.Orbits.Count + " orbits");
            Assert.Equal("Moon", view.Tail.Orbits[1].bodyName);
            for (int i = 1; i < view.Tail.Orbits.Count; i++)
                Assert.Equal(view.Tail.Orbits[i - 1].endUT, view.Tail.Orbits[i].startUT);
            Assert.All(view.Tail.Orbits, s => Assert.True(s.isPredicted));
        }

        [Fact]
        public void NoTail_WithoutTimeOrWithoutAPlace()
        {
            Assert.Null(LoopTails.Of(OnTheGround("g", 100.0, 200.0), 200.0, null, out _));
            Assert.Null(LoopTails.Of(Piece("a", 100.0, 200.0), 900.0, null, out string how));
            Assert.NotNull(how);
        }

        // ---- when

        private static GhostPlaybackLogic.LoopUnitSet Loop(List<Recording> recs, Action<Mission> with = null)
        {
            var tree = new RecordingTree { Id = "t", RootRecordingId = recs[0].RecordingId };
            foreach (Recording rec in recs)
                tree.Recordings[rec.RecordingId] = rec;
            var mission = new Mission("m", "t", "M") { LoopPlayback = true, LoopTimeUnit = LoopTimeUnit.Sec, LoopIntervalSeconds = 5000.0 };
            with?.Invoke(mission);
            return MissionLoopUnitBuilder.Build(new[] { mission }, new[] { tree }, recs, 30.0);
        }

        private static (double Until, string Next)? TailOf(GhostPlaybackLogic.LoopUnitSet units, int member)
            => units.UnitsByOwner.Values.Single().TryGetDrawnTail(member, out double until, out string next) ? (until, next) : ((double, string)?)null;

        [Fact]
        public void AnUnrecordedPause_IsDrawnToTheNextRecording_AndTimesNothing()
        {
            GhostPlaybackLogic.LoopUnitSet paused = Loop(new List<Recording> { Piece("a", 100.0, 200.0), Piece("b", 300.0, 400.0) });
            GhostPlaybackLogic.LoopUnit unit = paused.UnitsByOwner.Values.Single();

            Assert.Equal((300.0, "b"), TailOf(paused, 0));
            Assert.Null(TailOf(paused, 1));
            Assert.Equal(300.0, unit.MemberEndUT(0, 200.0));
            Assert.Equal((100.0, 400.0), (unit.SpanStartUT, unit.SpanEndUT));
        }

        [Fact]
        public void PiecesThatMeet_HaveNoTail()
            => Assert.Null(TailOf(Loop(new List<Recording> { Piece("a", 100.0, 200.0), Piece("b", 200.0, 400.0) }), 0));

        [Fact]
        public void APieceTheMissionLeavesOut_IsNotReachedByATail()
        {
            var recs = new List<Recording> { Piece("a", 100.0, 200.0), Piece("b", 300.0, 400.0) };
            var windows = new Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow>
            {
                [0] = new GhostPlaybackLogic.LoopUnit.MemberWindow(100.0, 200.0),
            };
            Assert.Same(windows, Drawn(windows, recs, 400.0));
            // Cut short by the selection, it ends where the player cut it.
            windows[0] = new GhostPlaybackLogic.LoopUnit.MemberWindow(100.0, 150.0);
            windows[1] = new GhostPlaybackLogic.LoopUnit.MemberWindow(300.0, 400.0);
            Assert.Same(windows, Drawn(windows, recs, 400.0));
        }

        [Theory]
        [InlineData(TerminalState.Orbiting, true)]
        [InlineData(TerminalState.SubOrbital, true)]
        [InlineData(TerminalState.Landed, true)]
        [InlineData(TerminalState.Splashed, true)]
        [InlineData(TerminalState.Destroyed, false)]
        [InlineData(TerminalState.Recovered, false)]
        [InlineData(TerminalState.Docked, false)]
        [InlineData(TerminalState.Boarded, false)]
        public void AfterItsLastRecording_AShipThatFlewOn_IsDrawnToTheEndOfTheFlight(TerminalState terminal, bool drawnOn)
        {
            var recs = new List<Recording> { Piece("a", 100.0, 200.0, terminal) };
            var windows = new Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow>
            {
                [0] = new GhostPlaybackLogic.LoopUnit.MemberWindow(100.0, 200.0),
            };
            Assert.Equal(drawnOn ? 900.0 : 200.0, Drawn(windows, recs, 900.0)[0].EndUT);
        }

        // Lane SAT-1: one stage press at UT 420.8 lets go of four satellites, and the flight is committed at UT 900. The commit
        // cuts the quiet coast of each 10 s after its last event (todo LOOP-RELEASED-SATELLITES-LEAVE-EARLY).
        // catches: the four gone from the map 10 s into every run, and the carrier alone for the other eight minutes.
        [Fact]
        public void SatellitesWhoseCoastTheCommitCut_AreDrawnToTheEndOfTheFlight()
        {
            const double split = 420.8, end = 900.0;
            Recording Coasting(string id, double start, double lastEventUT)
            {
                Recording rec = Piece(id, start, end, TerminalState.Orbiting, Orbit(start, end));
                rec.ChainId = null;
                rec.ChainIndex = -1;
                rec.TerminalOrbitBody = "Home";
                rec.TerminalOrbitSemiMajorAxis = 700000.0;
                for (double ut = start; ut <= end; ut += 0.1)
                    rec.Points.Add(new TrajectoryPoint { ut = ut, bodyName = "Home", altitude = 100000.0, rotation = Quaternion.identity });
                rec.TrackSections.Add(new TrackSection
                {
                    environment = SegmentEnvironment.ExoBallistic, referenceFrame = ReferenceFrame.OrbitalCheckpoint,
                    startUT = start, endUT = end, frames = new List<TrajectoryPoint>(), checkpoints = new List<OrbitSegment> { Orbit(start, end) },
                });
                rec.PartEvents.Add(new PartEvent { ut = lastEventUT, partPersistentId = 1u, eventType = PartEventType.LightOn });
                return rec;
            }
            // The carrier is steered to the end, so its recording is not cut.
            var recs = new List<Recording> { Coasting("carrier", 418.0, end) };
            var tree = new RecordingTree { Id = "t", RootRecordingId = "carrier" };
            var parted = new BranchPoint { Id = "split", UT = split, Type = BranchPointType.JointBreak };
            parted.ParentRecordingIds.Add("carrier");
            tree.BranchPoints.Add(parted);
            for (int k = 1; k <= 4; k++)
            {
                Recording satellite = Coasting("s" + k, split, split + 0.1);
                satellite.VesselPersistentId = (uint)k;
                satellite.ParentBranchPointId = "split";
                satellite.ParentAnchorRecordingId = "carrier";
                parted.ChildRecordingIds.Add(satellite.RecordingId);
                recs.Add(satellite);
            }
            recs[0].ChildBranchPointId = "split";
            foreach (Recording rec in recs)
                tree.Recordings[rec.RecordingId] = rec;
            for (int k = 1; k <= 4; k++)
            {
                Assert.True(RecordingOptimizer.TrimBoringTail(recs[k], recs));
                Assert.Equal(split + 0.1 + RecordingOptimizer.DefaultTailBufferSeconds, recs[k].EndUT, 3);
            }

            var mission = new Mission("m", "t", "M") { LoopPlayback = true, LoopTimeUnit = LoopTimeUnit.Sec, LoopIntervalSeconds = 1000.0 };
            GhostPlaybackLogic.LoopUnitSet units = MissionLoopUnitBuilder.Build(new[] { mission }, new[] { tree }, recs, 30.0);

            Assert.Equal(new[] { 0, 1, 2, 3, 4 }, units.UnitsByOwner.Values.Single().MemberIndices.OrderBy(i => i));
            Assert.Null(TailOf(units, 0));
            Dictionary<int, Recording> rows = LoopTails.RowsOf(units, recs);
            for (int k = 1; k <= 4; k++)
            {
                Assert.Equal((end, (string)null), TailOf(units, k));
                Assert.Equal(end, units.UnitsByOwner.Values.Single().MemberEndUT(k, recs[k].EndUT));
                OrbitSegment on = Assert.Single(rows[k].Tail.Orbits);
                Assert.Equal((recs[k].EndUT, end, 700000.0), (on.startUT, on.endUT, on.semiMajorAxis));
            }
        }

        private static Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> Drawn(
            Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> windows, List<Recording> recs, double spanEnd,
            params (uint Pid, string Guid)[] stations)
        {
            var tree = new RecordingTree { Id = "t", RootRecordingId = recs[0].RecordingId };
            foreach (Recording rec in recs)
                tree.Recordings[rec.RecordingId] = rec;
            return MissionLoopUnitBuilder.WithDrawnTails(windows, MissionStructureBuilder.Build(tree), recs,
                recs.Select((r, i) => (r.RecordingId, i)).ToDictionary(p => p.RecordingId, p => p.i), spanEnd, stations.ToList(),
                stationsRecordedAgain: true);
        }

        // catches: a piece of no length taken for the ship's next recording, so the ship is gone until the one after it (a probe
        // of the career for 7.8 million seconds). The last piece still says how the ship ended.
        [Theory]
        [InlineData(true, 300.0, null)]
        [InlineData(false, 300.0, null)]
        [InlineData(true, 450.0, null)]
        [InlineData(true, 450.0, TerminalState.Orbiting)]
        [InlineData(true, 450.0, TerminalState.Docked)]
        public void APieceOfNoLength_TakesNothingOver(bool behind, double at, TerminalState? endsAs)
        {
            Recording a = Piece("a", 100.0, 200.0, TerminalState.Orbiting), b = Piece("b", 300.0, 400.0, TerminalState.Orbiting),
                empty = Piece("empty", at, at, endsAs), c = Piece("c", 700.0, 800.0, TerminalState.Orbiting);
            var recs = behind ? new List<Recording> { a, b, empty, c } : new List<Recording> { a, empty, b, c };
            foreach (Recording rec in recs)
                rec.ChainIndex = recs.IndexOf(rec);
            Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> windows = recs.Select((r, i) => (r, i)).Where(p => p.r != empty)
                .ToDictionary(p => p.i, p => new GhostPlaybackLogic.LoopUnit.MemberWindow(p.r.StartUT, p.r.EndUT));
            Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> drawn = Drawn(windows, recs, 900.0);
            (double, string) Tail(Recording of) => (drawn[recs.IndexOf(of)].EndUT, drawn[recs.IndexOf(of)].NextRecordingId);
            Assert.Equal((300.0, "b"), Tail(a));
            Assert.Equal(endsAs == TerminalState.Docked ? (400.0, (string)null) : (700.0, "c"), Tail(b));
            Assert.Equal((900.0, (string)null), Tail(c));

            recs.Remove(c);
            windows.Remove(3);
            empty.TerminalStateValue = TerminalState.Destroyed;
            if (behind)
                Assert.Equal(400.0, Drawn(windows, recs, 900.0)[1].EndUT);
        }

        // catches: a second copy of a real station flying beside it for the rest of the flight; a ship drawn on its own orbit
        // while it is docked.
        [Fact]
        public void NoTail_ForARealStation_NorForADockedShip()
        {
            Recording a = Piece("a", 100.0, 200.0, TerminalState.Orbiting);
            a.VesselPersistentId = 7;
            var recs = new List<Recording> { a };
            var windows = new Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow>
            {
                [0] = new GhostPlaybackLogic.LoopUnit.MemberWindow(100.0, 200.0),
            };
            Assert.Same(windows, Drawn(windows, recs, 900.0, (7u, null)));
            Assert.NotSame(windows, Drawn(windows, recs, 900.0, (8u, null)));

            recs = new List<Recording> { Piece("a", 100.0, 200.0, TerminalState.Docked), Piece("b", 300.0, 400.0) };
            windows[1] = new GhostPlaybackLogic.LoopUnit.MemberWindow(300.0, 400.0);
            Assert.Same(windows, Drawn(windows, recs, 400.0));
        }

        // Mission 40 of the career: a depot of another mission, recorded for 11 s after the undock and again 274 s later.
        // catches: the depot gone in between; one that is drawn on after its last recording, or up to a recording that the
        // mission leaves out.
        [Fact]
        public void AStationTheFlightRecordsAgain_IsDrawnUpToThere_AndNotAfter()
        {
            Recording a = Piece("a", 100.0, 111.0, TerminalState.Landed), b = Piece("b", 385.0, 400.0, TerminalState.Landed);
            a.VesselPersistentId = b.VesselPersistentId = 7;
            var recs = new List<Recording> { a, b };
            var windows = new Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow>
            {
                [0] = new GhostPlaybackLogic.LoopUnit.MemberWindow(100.0, 111.0),
                [1] = new GhostPlaybackLogic.LoopUnit.MemberWindow(385.0, 400.0),
            };
            Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> drawn = Drawn(windows, recs, 900.0, (7u, null));
            Assert.Equal((385.0, 111.0, "b"), (drawn[0].EndUT, drawn[0].RecordedEndUT, drawn[0].NextRecordingId));
            Assert.Equal(7u, drawn[0].StationTail.StationPid);
            Assert.Equal(400.0, drawn[1].EndUT);

            // A ship of the flight goes on to the end, and asks for no real one.
            drawn = Drawn(windows, recs, 900.0, (8u, null));
            Assert.Null(drawn[0].StationTail);
            Assert.Equal((385.0, 900.0), (drawn[0].EndUT, drawn[1].EndUT));

            windows[0] = new GhostPlaybackLogic.LoopUnit.MemberWindow(100.0, 105.0);
            Assert.Same(windows, Drawn(windows, recs, 900.0, (7u, null)));
            windows[0] = new GhostPlaybackLogic.LoopUnit.MemberWindow(100.0, 111.0);
            windows.Remove(1);
            Assert.Same(windows, Drawn(windows, recs, 900.0, (7u, null)));
        }

        // The same through the whole build. Copies that overlap have no such tail: no scene asks there for the real station.
        [Theory]
        [InlineData(5000.0, true, false)]
        [InlineData(200.0, false, false)]
        [InlineData(200.0, false, true)]
        public void ALoopThatComesBackToADepot_DrawsItInBetween(double intervalSeconds, bool drawn, bool moved)
        {
            var world = new DockBranchStationConstraintTests.Stations();
            if (moved)
                world.Live[7] = new StationLiveOrbit { Found = true, OnSurface = true, Elements = new OrbitSegment { bodyName = "Mun" }, BodyRadius = 200000.0 };
            GhostPlaybackLogic.LoopUnitSet units = ComesBackToADepot(intervalSeconds, moved ? world : null);
            GhostPlaybackLogic.LoopUnit unit = units.UnitsByOwner.Values.Single();

            Assert.Equal(!drawn, GhostPlaybackLogic.UnitMemberOverlaps(unit));
            Assert.Equal(drawn, unit.HasStationTails);
            Assert.Equal(drawn ? (585.0, "again") : ((double, string)?)null, TailOf(units, 3));
            Assert.Null(TailOf(units, 4));
            Assert.Equal((100.0, 900.0), (unit.SpanStartUT, unit.SpanEndUT));
        }

        // catches: a depot the player drove away or flew off still leaving out the ghost of it that stands where the flight
        // knew it (todo LOOP-MOVED-DEPOT-HIDES-ITS-GHOST), and one that is in its place drawn twice.
        [Theory]
        [InlineData(0.005, true, true)]
        [InlineData(0.05, true, false)]
        [InlineData(0.0, false, false)]
        public void ADepotThePlayerMoved_HidesNothing(double degreesAway, bool onTheGround, bool inItsPlace)
        {
            var world = new DockBranchStationConstraintTests.Stations();
            world.Live[7] = new StationLiveOrbit
            {
                Found = true, OnSurface = onTheGround, Latitude = -0.1, Longitude = -74.6 + degreesAway,
                Elements = new OrbitSegment { bodyName = "Kerbin" }, BodyRadius = 600000.0,
            };
            GhostPlaybackLogic.LoopUnitSet units = ComesBackToADepot(5000.0, world);
            Assert.Equal((585.0, "again"), TailOf(units, 3));
            Assert.Equal(inItsPlace, units.UnitsByOwner.Values.Single().HasStationTails);
        }

        // catches: after a second dock the line of the depot's recordings goes on as the ship's, whose place was then read for the
        // depot's: a ship flown on drew a depot twice that stood in its place, and a moved depot still hid its ghost.
        [Theory]
        [InlineData(0.0, 0.0, true)]
        [InlineData(0.0, 1.0, true)]
        [InlineData(1.0, 0.0, false)]
        public void ADepotDockedTwice_IsJudgedByItsOwnPlace(double depotAway, double shipAway, bool hides)
        {
            Recording ship = Leg("ship", 1, 100, 200, TerminalState.Docked), docked = Leg("docked", 7, 200, 300, null),
                on = Leg("on", 1, 300, 700, TerminalState.Docked), depot = Leg("depot", 7, 300, 311, TerminalState.Landed, -74.6),
                again = Leg("again", 7, 585, 700, TerminalState.Docked), docked2 = Leg("docked2", 7, 700, 710, null),
                home = Leg("home", 1, 710, 900, TerminalState.Landed, -70.0), depot3 = Leg("depot3", 7, 710, 721, TerminalState.Landed, -74.6);
            var recs = new List<Recording> { ship, docked, on, depot, again, docked2, home, depot3 };
            var tree = new RecordingTree { Id = "t", RootRecordingId = "ship" };
            foreach (Recording rec in recs) tree.Recordings[rec.RecordingId] = rec;
            Join(tree, "dock", 200, BranchPointType.Dock, new[] { ship }, docked).TargetVesselPersistentId = 7;
            Join(tree, "undock", 300, BranchPointType.Undock, new[] { docked }, on, depot);
            Join(tree, "switch", 585, BranchPointType.VesselSwitchContinuation, new[] { depot }, again);
            Join(tree, "dock2", 700, BranchPointType.Dock, new[] { on, again }, docked2).TargetVesselPersistentId = 7;
            Join(tree, "undock2", 710, BranchPointType.Undock, new[] { docked2 }, home, depot3);
            var world = new DockBranchStationConstraintTests.Stations();
            world.Live[7] = StandsAt(-74.6 + depotAway); world.Live[1] = StandsAt(-70.0 + shipAway);
            var mission = new Mission("m", "t", "M") { LoopPlayback = true, LoopTimeUnit = LoopTimeUnit.Sec, LoopIntervalSeconds = 5000 };
            GhostPlaybackLogic.LoopUnitSet units = MissionLoopUnitBuilder.Build(new[] { mission }, new[] { tree }, recs, 30.0, world);
            Assert.Equal((585.0, "again"), TailOf(units, 3));
            Assert.Equal(hides, units.UnitsByOwner.Values.Single().HasStationTails);
        }

        // catches: one moved depot counting for every depot judged after it, so the next one, still in its place, was drawn twice.
        [Theory]
        [InlineData(0.0, 0.0, true, true)]
        [InlineData(1.0, 0.0, false, true)]
        [InlineData(0.0, 1.0, true, false)]
        public void TwoDepots_AreEachJudgedByTheirOwnPlace(double firstAway, double secondAway, bool hidesFirst, bool hidesSecond)
        {
            Recording ship = Leg("ship", 1, 100, 200, TerminalState.Docked), docked = Leg("docked", 7, 200, 300, null),
                on = Leg("on", 1, 300, 700, TerminalState.Docked), depot = Leg("depot", 7, 300, 311, TerminalState.Landed, -74.6),
                again = Leg("again", 7, 585, 600, TerminalState.Landed, -74.6), docked2 = Leg("docked2", 8, 700, 750, null),
                home = Leg("home", 1, 750, 1000, TerminalState.Landed, -70.0), second = Leg("second", 8, 750, 761, TerminalState.Landed, -60.0),
                secondAgain = Leg("secondAgain", 8, 900, 920, TerminalState.Landed, -60.0);
            var recs = new List<Recording> { ship, docked, on, depot, again, docked2, home, second, secondAgain };
            var tree = new RecordingTree { Id = "t", RootRecordingId = "ship" };
            foreach (Recording rec in recs) tree.Recordings[rec.RecordingId] = rec;
            Join(tree, "dock", 200, BranchPointType.Dock, new[] { ship }, docked).TargetVesselPersistentId = 7;
            Join(tree, "undock", 300, BranchPointType.Undock, new[] { docked }, on, depot);
            Join(tree, "switch", 585, BranchPointType.VesselSwitchContinuation, new[] { depot }, again);
            Join(tree, "dock2", 700, BranchPointType.Dock, new[] { on }, docked2).TargetVesselPersistentId = 8;
            Join(tree, "undock2", 750, BranchPointType.Undock, new[] { docked2 }, home, second);
            Join(tree, "switch2", 900, BranchPointType.VesselSwitchContinuation, new[] { second }, secondAgain);
            var world = new DockBranchStationConstraintTests.Stations();
            world.Live[7] = StandsAt(-74.6 + firstAway); world.Live[8] = StandsAt(-60.0 + secondAway);
            var mission = new Mission("m", "t", "M") { LoopPlayback = true, LoopTimeUnit = LoopTimeUnit.Sec, LoopIntervalSeconds = 5000 };
            GhostPlaybackLogic.LoopUnitSet units = MissionLoopUnitBuilder.Build(new[] { mission }, new[] { tree }, recs, 30.0, world);
            Assert.Equal((585.0, "again"), TailOf(units, 3));
            Assert.Equal((900.0, "secondAgain"), TailOf(units, 7));
            GhostPlaybackLogic.LoopUnit unit = units.UnitsByOwner.Values.Single();
            Assert.Equal((hidesFirst, hidesSecond), (unit.StationTailAt(3, 400.0) != null, unit.StationTailAt(7, 800.0) != null));
        }

        private static StationLiveOrbit StandsAt(double lon) => new StationLiveOrbit
        {
            Found = true, OnSurface = true, Latitude = -0.1, Longitude = lon,
            Elements = new OrbitSegment { bodyName = "Kerbin" }, BodyRadius = 600000.0,
        };

        private static Recording Leg(string id, uint pid, double start, double end, TerminalState? terminal, double? lon = null)
        {
            Recording rec = Piece(id, start, end, terminal);
            rec.VesselPersistentId = pid;
            rec.ChainId = null;
            rec.ChainIndex = -1;
            if (lon.HasValue)
                rec.TerminalPosition = new SurfacePosition { body = "Kerbin", latitude = -0.1, longitude = lon.Value };
            return rec;
        }

        private static BranchPoint Join(
            RecordingTree tree, string id, double ut, BranchPointType type, Recording[] parents, params Recording[] children)
        {
            var point = new BranchPoint { Id = id, UT = ut, Type = type };
            foreach (Recording parent in parents) { point.ParentRecordingIds.Add(parent.RecordingId); parent.ChildBranchPointId = id; }
            foreach (Recording child in children) { point.ChildRecordingIds.Add(child.RecordingId); child.ParentBranchPointId = id; }
            tree.BranchPoints.Add(point);
            return point;
        }

        [Fact]
        public void AStationIsElsewhere_OffTheOrbitItWasLeftOn()
        {
            Recording last = Piece("a", 100.0, 200.0, TerminalState.Orbiting);
            last.TerminalOrbitBody = "Kerbin";
            last.TerminalOrbitSemiMajorAxis = 700000.0;
            last.TerminalOrbitEpoch = 200.0;
            StationLiveOrbit At(double sma, double epoch) => new StationLiveOrbit
            {
                Found = true, BodyRadius = 600000.0, BodyGravParameter = StationMeetingPointTests.KerbinMu,
                Elements = new OrbitSegment { bodyName = "Kerbin", semiMajorAxis = sma, epoch = epoch },
            };
            Assert.False(StationTailPlace.IsElsewhere(last, At(700000.0, 5000.0), out _));
            Assert.True(StationTailPlace.IsElsewhere(last, At(720000.0, 200.0), out string why), why);
            Assert.True(StationTailPlace.IsElsewhere(last, new StationLiveOrbit { Found = true, OnSurface = true, Elements = new OrbitSegment { bodyName = "Kerbin" } }, out _));
            Assert.False(StationTailPlace.IsElsewhere(last, default(StationLiveOrbit), out _));
            last.TerminalStateValue = TerminalState.Recovered;
            Assert.False(StationTailPlace.IsElsewhere(last, At(720000.0, 200.0), out _));
            Assert.Equal(Parsek.Logistics.RouteOrchestrator.SurfaceProximityRadiusMeters, StationTailPlace.MaxGroundMeters);
        }

        private static GhostPlaybackLogic.LoopUnitSet ComesBackToADepot(double intervalSeconds, IBodyInfo world)
        {
            Recording Of(string id, uint pid, double start, double end, TerminalState? terminal)
            {
                Recording rec = Piece(id, start, end, terminal);
                rec.VesselPersistentId = pid;
                rec.ChainId = null;
                rec.ChainIndex = -1;
                return rec;
            }
            Recording ship = Of("ship", 1, 100.0, 200.0, TerminalState.Docked), docked = Of("docked", 7, 200.0, 300.0, null),
                on = Of("on", 1, 300.0, 900.0, TerminalState.Landed);
            Recording depot = Of("depot", 7, 300.0, 311.0, TerminalState.Landed), again = Of("again", 7, 585.0, 700.0, TerminalState.Landed);
            again.TerminalPosition = new SurfacePosition { body = "Kerbin", latitude = -0.1, longitude = -74.6 };
            var recs = new List<Recording> { ship, docked, on, depot, again };
            var tree = new RecordingTree { Id = "t", RootRecordingId = "ship" };
            foreach (Recording rec in recs)
                tree.Recordings[rec.RecordingId] = rec;
            BranchPoint At(string id, double ut, BranchPointType type, Recording parent, params Recording[] children)
            {
                var point = new BranchPoint { Id = id, UT = ut, Type = type };
                point.ParentRecordingIds.Add(parent.RecordingId);
                parent.ChildBranchPointId = id;
                foreach (Recording child in children)
                {
                    point.ChildRecordingIds.Add(child.RecordingId);
                    child.ParentBranchPointId = id;
                }
                tree.BranchPoints.Add(point);
                return point;
            }
            At("dock", 200.0, BranchPointType.Dock, ship, docked).TargetVesselPersistentId = 7;
            At("undock", 300.0, BranchPointType.Undock, docked, depot, on);
            At("switch", 585.0, BranchPointType.VesselSwitchContinuation, depot, again);

            var mission = new Mission("m", "t", "M") { LoopPlayback = true, LoopTimeUnit = LoopTimeUnit.Sec, LoopIntervalSeconds = intervalSeconds };
            return MissionLoopUnitBuilder.Build(new[] { mission }, new[] { tree }, recs, 30.0, world);
        }

        // catches: a ship that dashed 65 km in five seconds to the orbit of its tail, away from its map marker.
        [Fact]
        public void ATailFarFromTheLastSample_IsJumpedTo()
        {
            Recording rec = Piece("a", 100.0, 200.0, TerminalState.Orbiting, Orbit(100.0, 200.0));
            Recording view = LoopTails.Of(rec, 9000.0, null, out _);
            Assert.True(LoopTails.JumpsTo(view, 1001.0));
            Assert.True(LoopTails.JumpsTo(new ReaimedTrajectory(view, view.OrbitSegments), 1001.0));
            Assert.False(LoopTails.JumpsTo(view, 999.0));
            Assert.False(LoopTails.JumpsTo(rec, 65000.0));
        }

        // ---- the rows of the scenes

        private static (Recording A, Recording B, GhostPlaybackLogic.LoopUnitSet Units) Committed()
        {
            Recording a = OnTheGround("a", 100.0, 200.0, null), b = OnTheGround("b", 300.0, 400.0);
            RecordingStore.AddCommittedInternal(a);
            RecordingStore.AddCommittedInternal(b);
            return (a, b, Loop(new List<Recording> { a, b }));
        }

        [Fact]
        public void TheRows_AreTheRecordings_WhileNothingFlies()
        {
            (Recording a, _, GhostPlaybackLogic.LoopUnitSet units) = Committed();
            LoopTails.Show(null);
            Assert.Same(RecordingStore.CommittedRecordings, PlaybackRows.All);
            LoopTails.Show(units);
            Assert.NotSame(a, PlaybackRows.All[0]);
            LoopTails.Show(null);
            Assert.Same(RecordingStore.CommittedRecordings, PlaybackRows.All);
        }

        [Fact]
        public void ARowDrawnOn_IsOneObject_AndFollowsItsRecording()
        {
            (Recording a, Recording b, GhostPlaybackLogic.LoopUnitSet units) = Committed();
            LoopTails.Show(units);
            Recording row = PlaybackRows.All[0];
            Assert.Same(a, row.Flown);
            Assert.Same(b, PlaybackRows.All[1]);
            Assert.Same(a, PlaybackRows.WithoutTails[0]);
            Assert.Same(row, PlaybackRows.Drawn(a));
            Assert.Same(b, PlaybackRows.Drawn(b));
            Assert.Equal(300.0, row.TrackSections.Last().endUT);

            a.VesselName = "Renamed";
            a.VesselSpawned = true;
            LoopTails.Show(units);
            Assert.Same(row, PlaybackRows.All[0]);
            Assert.Equal(("Renamed", true), (row.VesselName, row.VesselSpawned));
            Assert.Single(logLines, l => l.Contains("[LoopTail]") && l.Contains("drawn past its end: recording=a"));
        }

        // catches: the view of a recording served for the one that took its place in the list in mid-frame.
        [Fact]
        public void ARowThatMoved_IsTheRecordingThatStandsThere()
        {
            (_, Recording b, GhostPlaybackLogic.LoopUnitSet units) = Committed();
            LoopTails.Show(units);
            RecordingStore.RemoveCommittedAt(0, null);
            Assert.Same(b, PlaybackRows.All[0]);
        }

        // ---- a launch that is aimed again

        private static OrbitSegment Conic(string body, double start, double end, double lan, double sma = 1e7) => new OrbitSegment
        {
            bodyName = body, startUT = start, endUT = end, epoch = start, semiMajorAxis = sma, longitudeOfAscendingNode = lan,
        };

        private static List<OrbitSegment> Behind(OrbitSegment last, params OrbitSegment[] tail)
            => ReaimPlaybackResolver.AddTail(new List<OrbitSegment> { last }, tail, "Sun",
                "Duna", 40.0, "Kerbin", 15.0, 1000.0, 0.0, 5000.0);

        [Fact]
        public void ATailAtTheTarget_IsTurnedWithTheArrival()
        {
            List<OrbitSegment> drawn = Behind(Conic("Duna", 5000.0, 6000.0, 50.0), Conic("Duna", 6000.0, 7000.0, 10.0));
            Assert.Equal(50.0, drawn[1].longitudeOfAscendingNode, 6);
            Assert.Equal((6000.0, 7000.0), (drawn[1].startUT, drawn[1].endUT));
        }

        [Fact]
        public void ATailBeforeTheDeparture_IsTurnedWithTheLaunch()
            => Assert.Equal(25.0, Behind(Conic("Kerbin", 100.0, 200.0, 25.0), Conic("Kerbin", 200.0, 400.0, 10.0))[1].longitudeOfAscendingNode, 6);

        // catches: a ship drawn on its recorded way round the Sun, which this launch does not fly.
        [Fact]
        public void ATailRoundTheSun_GoesOnAlongTheWindowsOwnOrbit()
        {
            OrbitSegment tail = Behind(Conic("Sun", 1500.0, 2000.0, 77.0, 2e10), Conic("Sun", 2000.0, 3000.0, 10.0, 1.5e10))[1];
            Assert.Equal((77.0, 2e10, 1500.0), (tail.longitudeOfAscendingNode, tail.semiMajorAxis, tail.epoch));
            Assert.Equal((2000.0, 3000.0, true), (tail.startUT, tail.endUT, tail.isPredicted));
        }
    }
}
