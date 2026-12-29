using System;
using System.Collections.Generic;
using Xunit;
using BodyRotation = Parsek.TrajectoryMath.BoundaryFrame.BodyRotation;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek.Tests.LoopRules
{
    // The plain map icon between two samples stands on the path the flight view draws there.
    [Collection("Sequential")]
    public class MapIconBetweenSamplesTests : IDisposable
    {
        public MapIconBetweenSamplesTests() => LoopFlight.ResetProduct();

        public void Dispose() => LoopFlight.ResetProduct();

        // catches: an icon taken evenly in latitude and longitude, which bends round a pole beside the ghost (475 m at Vall),
        // and one left on the straight line where the ghost is drawn on its coast arc.
        [Theory]
        [InlineData(SegmentEnvironment.ExoBallistic)]
        [InlineData(SegmentEnvironment.Atmospheric)]
        public void AFastPassOverThePole_TheIconIsOnTheDrawnPath(SegmentEnvironment environment)
        {
            using (LoopWorld world = LoopWorld.Stock())
            {
                CelestialBody mun = world["Mun"];
                var turning = new BodyRotation
                {
                    BodyName = "Mun", Radius = mun.Radius, GravParameter = mun.gravParameter,
                    RotationPeriod = mun.rotationPeriod, InitialRotationDeg = mun.initialRotation, Rotates = true,
                };
                // 25 km high, 6 km/s, 3 km beside the pole's axis.
                Assert.True(TwoBodyOrbit.TryCreate(new Vector3d(3e3, 0, mun.Radius + 25e3), new Vector3d(0, 6000, 0), mun.gravParameter, 1000.0, out TwoBodyOrbit pass));
                var points = new List<TrajectoryPoint>();
                for (double ut = 988.5; ut <= 1012.0; ut += 3.0)
                {
                    Assert.True(TrajectoryMath.BoundaryFrame.TryStoredFrameToBodyFixed(pass.GetPositionAtUT(ut), turning, ut, out double lat, out double lon, out double alt));
                    points.Add(new TrajectoryPoint { ut = ut, latitude = lat, longitude = lon, altitude = alt, bodyName = "Mun", rotation = UnityEngine.Quaternion.identity });
                }
                var rec = new Recording { RecordingId = "pass", Points = points };
                rec.TrackSections.Add(new TrackSection
                {
                    startUT = points[0].ut, endUT = points[points.Count - 1].ut, environment = environment,
                    referenceFrame = ReferenceFrame.Absolute, frames = new List<TrajectoryPoint>(points),
                });
                world.StandAt(1000.0, "Mun");
                var icon = new GhostMapPlacementResolver("GhostMap", "Map marker", "between-samples-", null, n => world[n]);
                ParsekFlightGhostPositioner flight = ReplayProbe.NewPositioner(GhostPlaybackLogic.LoopUnitSet.Empty, out _);
                double worstEven = 0.0;
                for (double ut = 990.0; ut <= 1009.0; ut += 0.7)
                {
                    int cached = -1, flightCached = -1;
                    Assert.True(icon.TryResolve(rec, 0, ut, 0.0, ref cached, out GhostMapPlacementResolver.GhostMapPlacement at), "icon " + ut + " " + at.Refusal);
                    Assert.True(flight.TryResolvePointWorldPosition(points, ref flightCached, ut, out Vector3d ghost, rec.TrackSections,
                        CoastArcScope.ForFlatPoints(rec.TrackSections, ut)), "ghost " + ut);
                    Assert.InRange((at.WorldPos - ghost).magnitude, 0.0, 0.01);
                    Vector3d even = mun.GetWorldSurfacePosition(at.Sampled.latitude, at.Sampled.longitude, at.Sampled.altitude);
                    worstEven = Math.Max(worstEven, (even - ghost).magnitude);
                }
                Assert.True(worstEven > 200.0, "the pass does not tell the two ways apart: " + worstEven);
            }
        }
    }
}
