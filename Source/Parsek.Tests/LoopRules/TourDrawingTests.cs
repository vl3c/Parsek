using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests.LoopRules
{
    /// <summary>Where the flight view and the map draw the ships of a tour beside the one that flies it, at the moments the
    /// tour has no turned part of the flight for them.</summary>
    [Collection("Sequential")]
    public class TourDrawingTests : IDisposable
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        private readonly ITestOutputHelper output;
        private readonly LoopWorld world;

        public TourDrawingTests(ITestOutputHelper output)
        {
            this.output = output;
            LoopFlight.ResetProduct();
            world = LoopWorld.Stock();
        }

        public void Dispose()
        {
            world.Dispose();
            LoopFlight.ResetProduct();
        }

        private static TrajectoryPoint On(string body, double ut, double lat, double lon, double altitude)
            => new TrajectoryPoint
            {
                ut = ut, bodyName = body, latitude = lat, longitude = lon, altitude = altitude, rotation = Quaternion.identity,
                recordedGroundClearance = double.NaN,
            };

        // The ship of the flight down on Duna, and one that came off it there and stays.
        private LoopFlight WithAShipLeftOnDuna(bool stoodInTheBackground, out Recording left)
        {
            ForgedFlight f = ForgedFlights.Make(world, "kerbin-duna-and-back");
            f.PutInStore();
            Recording ship = f.Committed.OrderBy(r => r.StartUT).Last(r => r.TrackSections.Any(s => s.environment == SegmentEnvironment.SurfaceStationary
                && s.frames.Count > 0 && s.frames[0].bodyName == "Duna"));
            TrackSection stood = ship.TrackSections.Last(s => s.environment == SegmentEnvironment.SurfaceStationary && s.frames[0].bodyName == "Duna");
            double from = stood.startUT, until = stood.startUT + 0.5 * (stood.endUT - stood.startUT);
            TrajectoryPoint at = stood.frames[0];
            var frames = new List<TrajectoryPoint>
            {
                On("Duna", from, at.latitude, at.longitude + 0.01, at.altitude), On("Duna", until, at.latitude, at.longitude + 0.01, at.altitude),
            };
            left = new Recording
            {
                RecordingId = "left", TreeId = f.Tree.Id, VesselName = "Left", VesselPersistentId = 778u,
                RecordedVesselGuid = Guid.NewGuid().ToString("N"), ParentBranchPointId = "leaves", StartBodyName = "Duna",
                StartSituation = "Landed", TerminalStateValue = TerminalState.Landed, ExplicitStartUT = from, ExplicitEndUT = until,
                Points = new List<TrajectoryPoint>(frames),
            };
            if (stoodInTheBackground)
                left.SurfacePos = new SurfacePosition { body = "Duna", latitude = at.latitude, longitude = at.longitude + 0.01, altitude = at.altitude };
            left.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.SurfaceStationary, referenceFrame = ReferenceFrame.Absolute, startUT = from, endUT = until,
                frames = frames, checkpoints = new List<OrbitSegment>(),
            });
            var bp = new BranchPoint { Id = "leaves", UT = from, Type = BranchPointType.Undock };
            bp.ParentRecordingIds.Add(ship.RecordingId);
            bp.ChildRecordingIds.Add(left.RecordingId);
            f.Tree.BranchPoints.Add(bp);
            f.Tree.Recordings[left.RecordingId] = left;
            RecordingStore.AddRecordingWithTreeForTesting(left);
            LoopFlight flight = LoopFlight.FromStore(world, "leaves a ship on Duna").Loop();
            Assert.Null(flight.Refusal);
            Assert.True(flight.Unit.DrawsEachLaunch, "not a tour");
            return flight;
        }

        // catches: the map turning a ship that stands on Duna by the whole time since it was recorded, once the ship of the
        // tour is on its way home, while the flight view leaves it where it stands (mission 48 of the career: 561 km).
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void AShipLeftOnTheGround_StandsThere_WhereverTheTourIs(bool stoodInTheBackground)
        {
            LoopFlight flight = WithAShipLeftOnDuna(stoodInTheBackground, out Recording left);
            int member = flight.Committed.FindIndex(r => r.RecordingId == "left");
            var probe = new ReplayProbe(flight);
            int after = 0;
            foreach (LaunchTable.Launch launch in LaunchTable.First(flight.Unit, 2))
                for (int n = 0; n < 200; n++)
                {
                    double live = launch.UT + (launch.EndUT - launch.UT) * (n + 0.37) / 200.0;
                    var shown = new List<ProbeGhost>();
                    probe.Member(member, live, shown);
                    if (shown.Count == 0)
                        continue;
                    ProbeGhost g = Assert.Single(shown);
                    string when = g.ReplayUT.ToString("F0", IC) + " of " + left.EndUT.ToString("F0", IC);
                    Assert.True(g.Placed, "not drawn at " + when + ": " + g.Reason);
                    Assert.True(probe.Map(member, live, out ProbeGhost map) && map.Placed, "not on the map at " + when + ": " + map.Reason);
                    world.StandAt(live, "Duna");
                    TrajectoryPoint p = left.Points[0];
                    Vector3d stood = world["Duna"].GetWorldSurfacePosition(p.latitude, p.longitude, p.altitude).xzy + world.BodyPos("Duna", live);
                    Assert.True((g.Pos - stood).magnitude < 5.0, "drawn " + (g.Pos - stood).magnitude.ToString("F0", IC) + " m off at " + when);
                    Assert.True((map.Pos - stood).magnitude < 5.0, "on the map " + (map.Pos - stood).magnitude.ToString("F0", IC) + " m off at " + when);
                    if (g.ReplayUT > left.EndUT + 1e5)
                        after++;
                }
            Assert.True(after > 20, after + " places after the tour left Duna");
        }
    }
}
