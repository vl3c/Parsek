using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek.Tests.LoopRules
{
    /// <summary>A ship that coasts to the end of its record after its last moon, in a loop round one planet.</summary>
    [Collection("Sequential")]
    public class LastMoonTests : IDisposable
    {
        private readonly LoopWorld world;

        public LastMoonTests()
        {
            LoopFlight.ResetProduct();
            world = LoopWorld.Stock();
        }

        public void Dispose()
        {
            world.Dispose();
            LoopFlight.ResetProduct();
        }

        // catches: the last sample left on the recorded path, so that the ship sweeps over to it at the end of its coast.
        [Fact]
        public void AShipThatGoesWhereTheMoonSendsIt_DoesSoToItsLastSample()
        {
            ForgedFlight f = ForgedFlights.Make(world, "kerbin-minmus-orbit");
            f.PutInStore();
            OrbitSegment laps = f.Committed.SelectMany(r => r.OrbitSegments).Last(s => s.bodyName == "Minmus");
            Recording probe = ProbeLetGo.Add(world, f, 0.5 * (laps.startUT + laps.endUT), 60.0, ProbeLetGo.Away(150.0), 90000.0).Recording;
            OrbitSegment coast = probe.OrbitSegments.Last();
            Assert.Equal("Kerbin", coast.bodyName);
            TrajectoryMath.BoundaryFrame.BodyRotation kerbin = ((IStationGeometrySource)world.Bodies).BodyRotationOf("Kerbin").Value;
            Assert.True(TwoBodyOrbit.TryCreateFromSegmentStoredFrame(coast, kerbin.GravParameter, out TwoBodyOrbit recorded));
            var frames = new List<TrajectoryPoint>();
            for (int i = 0; i <= 10; i++)
            {
                double ut = coast.startUT + 0.1 * i * (coast.endUT - coast.startUT);
                Assert.True(TrajectoryMath.BoundaryFrame.TryStoredFrameToBodyFixed(recorded.GetPositionAtUT(ut), kerbin, ut, out double lat, out double lon, out double alt));
                frames.Add(new TrajectoryPoint { ut = ut, latitude = lat, longitude = lon, altitude = alt, bodyName = "Kerbin" });
            }
            probe.Points.AddRange(frames);
            probe.TrackSections.Add(new TrackSection
            {
                referenceFrame = ReferenceFrame.Absolute, environment = SegmentEnvironment.ExoBallistic,
                startUT = coast.startUT, endUT = coast.endUT, frames = frames,
            });
            GhostPlaybackLogic.LoopUnit unit = LoopFlight.FromStore(world, "last-moon").Loop().Unit;
            double furthest = 0.0;
            for (long launch = 0; launch < 6; launch++)
            {
                Assert.True(unit.Launches.TryGetAimedLaunch(launch, out MoonTurn moon, out MoonLaunch aim));
                IPlaybackTrajectory drawn = moon.AimedTrajectory(probe, aim);
                OrbitSegment last = drawn.OrbitSegments.Last();
                Assert.Equal(coast.endUT, last.endUT, 3);
                Assert.True(TwoBodyOrbit.TryCreateFromSegmentStoredFrame(last, kerbin.GravParameter, out TwoBodyOrbit flown));
                foreach (TrajectoryPoint p in new[] { drawn.TrackSections.Last().frames.Last(), drawn.Points.Last() })
                {
                    Assert.Equal(coast.endUT, p.ut, 3);
                    Assert.Equal(flown.GetPositionAtUT(p.ut).magnitude - kerbin.Radius, p.altitude, 0);
                }
                furthest = Math.Max(furthest, (flown.GetPositionAtUT(coast.endUT) - recorded.GetPositionAtUT(coast.endUT)).magnitude);
            }
            Assert.True(furthest > 1e5, "the coasts end where the recorded one did, " + furthest + " m off");
        }
    }
}
