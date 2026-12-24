using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Logistics;
using Parsek.Tests.Generators;
using UnityEngine;
using Xunit;

namespace Parsek.Tests.LoopRules
{
    /// <summary>A flight that meets a base on the ground asks for the ground the base stands on, and for nothing else.</summary>
    [Collection("Sequential")]
    public class GroundBaseTests : IDisposable
    {
        private readonly LoopWorld world;
        private readonly List<string> log = new List<string>();

        public GroundBaseTests()
        {
            LoopFlight.ResetProduct();
            world = LoopWorld.Stock();
        }

        public void Dispose()
        {
            world.Dispose();
            LoopFlight.ResetProduct();
        }

        private static string Launches(LoopFlight f)
            => string.Join(" ", LaunchTable.First(f.Unit, 5).Select(l => l.UT.ToString("F1", System.Globalization.CultureInfo.InvariantCulture)));

        private LoopFlight Again(LoopFlight f, bool asRoute)
        {
            StationLaunchCommitment.ResetForTesting();
            StationLoopCancel.ResetForTesting();
            ParsekLog.TestSinkForTesting = log.Add;
            ParsekLog.VerboseOverrideForTesting = true;
            RouteStore.ResetForTesting();
            LoopFlight again = LoopFlight.FromStore(world, f.Name);
            return asRoute ? again.AsRoute() : again.Loop();
        }

        // catches: the ghost of a flight to a base that was taken away, or driven off, sent off without waiting for the moon.
        [Theory]
        [InlineData(false, false)]
        [InlineData(false, true)]
        [InlineData(true, false)]
        [InlineData(true, true)]
        public void ABaseThatIsGoneOrMoved_LeavesTheLaunchesWhereTheyWere(bool asRoute, bool moved)
        {
            LoopFlight f = ForgedFlights.Play(world, "kerbin-ground-mun-base", asRoute);
            string there = Launches(f);
            uint pid = world.StationPids.Single();
            if (moved)
                world.AddBase(pid, null, "base", "Mun", 40.0, 10.0, 500.0);
            else
                world.RemoveStation(pid);

            LoopFlight after = Again(f, asRoute);

            Assert.Equal(there, Launches(after));
            Assert.True(Situations.Judge(after, RuleAudit.Run(after, 5)).Where(b => b.Rule == LoopRule.EdgeJump).All(b => b.Size < 0.03));
        }

        // As the game builds it, which knows the moons' own orbits: the whole flight turns to where the Mun is. And catches the
        // ghost on its way when the player updates moved to another place, because the base is its ground from then on.
        [Fact]
        public void AFlightToAMunBase_TurnsToTheMun_AndARunUnderWayAtTheUpdateIsFinishedAsItWasStarted()
        {
            LoopFlight f = ForgedFlights.Play(world, "kerbin-ground-mun-base", false);
            GhostPlaybackLogic.LoopUnit Unit(double trueFromUT)
            {
                f.Mission.LoopTrueWindowsFromUT = trueFromUT;
                return MissionLoopUnitBuilder.Build(new List<Mission> { f.Mission }, f.Trees, f.Committed, 30.0, new MoonSystemBodies())
                    .UnitsByOwner.Values.Single();
            }
            double run = f.Unit.SpanEndUT - f.Unit.SpanStartUT, updated = f.NowUT + 2.5 * run;

            GhostPlaybackLogic.LoopUnit unit = Unit(f.NowUT);
            Assert.IsType<MoonTurn>(unit.RelaunchSchedule?.LadderGrid);
            Assert.InRange(LaunchTable.First(unit, 1).Single().UT, f.NowUT, f.NowUT + 7.0 * 3600.0);
            Assert.Null(unit.EarlierRun);

            unit = Unit(updated);
            Assert.NotNull(unit.EarlierRun);
            // 1.0.5 waited for nothing: it launched as it was switched on, and again as soon as it could.
            Assert.Equal(f.NowUT, unit.EarlierRun.Unit.PhaseAnchorUT, 3);
            Assert.InRange(unit.EarlierRun.UntilUT, updated, updated + unit.EarlierRun.Unit.CadenceSeconds);
            Assert.InRange(LaunchTable.First(unit, 1).Single().UT, unit.EarlierRun.UntilUT - 0.01, double.MaxValue);
        }

        // catches: a base that has since been flown into orbit left out as if it still stood on the ground.
        [Fact]
        public void ABaseThatIsInOrbitNow_IsJudgedAsAStation()
        {
            LoopFlight f = ForgedFlights.Play(world, "kerbin-ground-mun-base", false);
            world.AddStation(world.StationPids.Single(), null, "base", new OrbitSegment { bodyName = "Mun", semiMajorAxis = 250e3 });

            Again(f, false);

            Assert.DoesNotContain(log, l => l.Contains("stood on the ground"));
            Assert.Contains(log, l => l.Contains("ExtractConstraints: tree=") && l.Contains("VesselOrbital("));
        }

        // catches: a station that was met in orbit and has landed since taken for a base: its dock stays in space,
        // with the recorded one.
        [Fact]
        public void AStationThatHasLandedSince_IsReadAsRecorded()
        {
            LoopFlight f = ForgedFlights.Play(world, "kerbin-ground-mun-station", false);
            world.AddBase(world.StationPids.Single(), null, "station", "Mun", 0.0, 0.0, 500.0);

            Again(f, false);

            Assert.DoesNotContain(log, l => l.Contains("stood on the ground"));
            Assert.Contains(log, l => l.Contains("ExtractConstraints: tree=") && l.Contains("VesselOrbital("));
            Assert.Contains(log, l => l.Contains("Station of a loop: ") && l.Contains("inPlace=false class=NotAnOrbit "));
        }

        // catches: the loop of a drive between two rovers, or of any trip with no orbit in it, put on another clock.
        [Theory]
        [InlineData("rover-route-recorded")]
        [InlineData("rover-relay-recorded")]
        public void ADriveToABase_KeepsItsClock(string fixture)
        {
            LoopFlight f = LoopFlight.Fixture(world, fixture).Loop();
            Assert.Equal(f.NowUT, LaunchTable.First(f.Unit, 1).Single().UT, 6);
        }

        // ------------------------------------------------------------------ what the recording says of the vessel met

        private static TrackSection Recorded(string body, double seconds, Func<double, Vector3d> latLonAlt, int samples = 21) => new TrackSection
        {
            referenceFrame = ReferenceFrame.Relative, environment = SegmentEnvironment.Approach, startUT = 1000.0, endUT = 1000.0 + seconds,
            anchorVesselId = 77, frames = new List<TrajectoryPoint>(),
            bodyFixedFrames = Enumerable.Range(0, samples).Select(i => i * seconds / (samples - 1)).Select(t => new TrajectoryPoint
            {
                ut = 1000.0 + t, bodyName = body, latitude = latLonAlt(t).x, longitude = latLonAlt(t).y, altitude = latLonAlt(t).z,
                rotation = new Quaternion(0f, 0f, 0f, 1f),
            }).ToList(),
        };

        // A round, level orbit over the equator as the turning ground sees it.
        private TrackSection Orbiting(string body, double radius, double seconds)
        {
            double rate = 360.0 / (2.0 * Math.PI * Math.Sqrt(radius * radius * radius / world[body].gravParameter)) - 360.0 / world[body].rotationPeriod;
            return Recorded(body, seconds, t => new Vector3d(0.0, rate * t, radius - world[body].Radius));
        }

        private bool? Stands(TrackSection s) => MissionPeriodicity.StandsOnTheGround(s, true, world.Bodies, out _);

        [Fact]
        public void OnlyAVesselThatKeepsItsPlaceBelowAnyOrbit_StoodOnTheGround()
        {
            Assert.True(Stands(Recorded("Mun", 60.0, t => new Vector3d(3.0, 40.0, 700.0))));
            Assert.True(Stands(Recorded("Kerbin", 60.0, t => new Vector3d(3.0, 40.0 + 1e-4 * t / 60.0, 0.3 * Math.Sin(t))))); // afloat
            Assert.True(Stands(Recorded("Gilly", 1.0, t => new Vector3d(3.0, 40.0, 5000.0))));
            Assert.False(Stands(Recorded("Mun", 60.0, t => new Vector3d(3.0, 40.0 + 0.5 * t / 60.0, 700.0)))); // driven at 29 m/s
            Assert.False(Stands(Orbiting("Mun", 214e3, 5.0)));
            Assert.False(Stands(Orbiting("Gilly", 20e3, 60.0)));
            // It keeps its place over the ground too, but in its orbit.
            Assert.False(Stands(Recorded("Kerbin", 600.0, t => new Vector3d(0.0, 40.0, 2863334.0))));
            // Whole laps bring a station back over nearly the same place.
            double lap = 2.0 * Math.PI / (Math.Sqrt(world["Gilly"].gravParameter / 8e12) - 2.0 * Math.PI / world["Gilly"].rotationPeriod);
            Assert.False(Stands(Orbiting("Gilly", 20e3, lap)));
            // Too short to tell, and nothing to tell it from.
            Assert.Null(Stands(Recorded("Mun", 0.04, t => new Vector3d(3.0, 40.0, 700.0), 2)));
            TrackSection bare = Recorded("Mun", 60.0, t => new Vector3d(3.0, 40.0, 700.0));
            bare.bodyFixedFrames = null;
            Assert.Null(Stands(bare));
        }

        // catches: a dock with a station in a low orbit, or on a pass low over the ground, taken for a landing.
        [Fact]
        public void ADockIsOnTheGround_WhereTheShipOrTheVesselBesideItStands()
        {
            string Ground(TrackSection last, TerminalState end = TerminalState.Docked)
            {
                // The ship 100 m above the vessel beside it.
                last.frames = last.bodyFixedFrames.Select(p => new TrajectoryPoint
                {
                    ut = p.ut, bodyName = p.bodyName, latitude = 0.0, longitude = 100.0, altitude = 0.0, rotation = new Quaternion(0f, 0f, 0f, 1f),
                }).ToList();
                TrackSection before = Recorded("Mun", 60.0, t => new Vector3d(3.0, 40.0, 800.0));
                before.startUT = 900.0;
                before.endUT = 1000.0;
                before.environment = SegmentEnvironment.SurfaceStationary;
                return MissionPeriodicity.DockedOnTheGroundOf(
                    new Recording { TerminalStateValue = end, TrackSections = new List<TrackSection> { last, before } }, world.Bodies);
            }
            TrackSection onAPort = Recorded("Mun", 60.0, t => new Vector3d(3.0, 40.0, 800.0));
            Assert.Equal("Mun", Ground(onAPort));
            Assert.Null(Ground(onAPort, TerminalState.Orbiting));
            Assert.Null(Ground(Orbiting("Mun", 208e3, 5.0)));
            TrackSection drives = Recorded("Duna", 60.0, t => new Vector3d(3.0, 40.0 + 1e-3 * t, 800.0));
            Assert.Null(Ground(drives));
            drives.environment = SegmentEnvironment.SurfaceMobile;
            Assert.Equal("Duna", Ground(drives));
        }

        // catches: the ground of a base left out when the ship itself never came to stand there: it is recorded low over an airless
        // moon, which alone waits for no ground.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void AShipThatDocksWithoutLanding_WaitsForTheGroundOfItsBase(bool baseStands)
        {
            // The ship 100 m above what it meets, which stands still or crosses the ground at 50 m/s.
            TrackSection meeting = Recorded("Mun", 60.0, t => new Vector3d(3.0, 40.0 + (baseStands ? 0.0 : 0.0143 * t), 800.0));
            meeting.frames = meeting.bodyFixedFrames.Select(p => new TrajectoryPoint
            {
                ut = p.ut, bodyName = p.bodyName, latitude = 0.0, longitude = 100.0, altitude = 0.0, rotation = new Quaternion(0f, 0f, 0f, 1f),
            }).ToList();
            var ship = new Recording
            {
                RecordingId = "ship", VesselName = "ship", VesselPersistentId = 5, ExplicitStartUT = 0.0, ExplicitEndUT = 1060.0,
                OrbitSegments = new List<OrbitSegment>
                {
                    new OrbitSegment { bodyName = "Kerbin", startUT = 0.0, endUT = 500.0, semiMajorAxis = 7e5 },
                    new OrbitSegment { bodyName = "Mun", startUT = 500.0, endUT = 1000.0, semiMajorAxis = 2.2e5 },
                },
                TrackSections = new List<TrackSection> { meeting },
            };
            var windows = new Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> { [0] = new GhostPlaybackLogic.LoopUnit.MemberWindow(0.0, 1060.0) };

            ConstraintExtraction x = MissionPeriodicity.ExtractConstraints(null, windows, new List<Recording> { ship }, world.Bodies);

            Assert.Equal(baseStands ? Support.Supported : Support.UnsupportedRendezvous, x.Support);
            Assert.Equal(baseStands, x.Constraints.Any(c => c.Kind == ConstraintKind.Rotation && c.BodyName == "Mun"));
        }
    }
}
