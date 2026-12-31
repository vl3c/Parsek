using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// A place read as latitude and longitude and put back is the same place, far out round the Sun too (todo
    /// SUN-LEG-DRAWN-757M-ASIDE). Stock CelestialBody.GetLatitude and GetLongitude multiply by the float 57.29578f, so the
    /// angle comes out 1.17e-8 of itself too large; GetLatLonAlt uses the exact number.
    /// </summary>
    [Collection("Sequential")]
    public class FarPlaceReadTests : IDisposable
    {
        private const double FromUT = 1000000.0, ToUT = FromUT + 2.0e7;

        private readonly LoopWorld world = LoopWorld.Stock();

        public FarPlaceReadTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.ResetForTesting();
        }

        public void Dispose()
        {
            RecordingStore.ResetForTesting();
            world.Dispose();
            ParsekLog.ResetTestOverrides();
        }

        // catches: the ship drawn up to 757 m aside on an orbit round the Sun whose piece of the recording holds a point too.
        [Fact]
        public void RoundTheSun_AShipIsDrawnOnItsOrbit_WhenThePieceHoldsAPointToo()
        {
            var orbit = new OrbitSegment
            {
                bodyName = "Sun", startUT = FromUT, endUT = ToUT, epoch = FromUT, semiMajorAxis = 2.05e10, eccentricity = 0.02,
                inclination = 0.1, meanAnomalyAtEpoch = 1.0,
            };
            var section = new TrackSection
            {
                referenceFrame = ReferenceFrame.OrbitalCheckpoint, environment = SegmentEnvironment.ExoBallistic, startUT = FromUT, endUT = ToUT,
                checkpoints = new List<OrbitSegment> { orbit },
                frames = new List<TrajectoryPoint> { new TrajectoryPoint { ut = FromUT, bodyName = "Sun", altitude = 2.0e10 } },
            };
            var rec = new Recording
            {
                RecordingId = "ship", VesselName = "Ship", TreeId = "t", TrackSections = new List<TrackSection> { section },
                // No flat orbits: this read takes those first, and the draw takes the piece.
                OrbitSegments = new List<OrbitSegment>(), Points = section.frames.ToList(),
            };
            ParsekFlightGhostPositioner positioner = ReplayProbe.NewPositioner(GhostPlaybackLogic.LoopUnitSet.Empty, out _);
            for (int k = 0; k <= 40; k++)
            {
                double ut = FromUT + 1.0 + (ToUT - FromUT - 2.0) * k / 40.0;
                world.StandAt(ut, "Sun");
                Assert.True(positioner.TryResolvePlaybackWorldPosition(0, rec, new GhostPlaybackState(), ut, out Vector3d at));
                Assert.InRange((at - world["Sun"].position - world.OrbitPos(orbit, ut).xzy).magnitude, 0.0, 0.05);
            }
        }

        // Only a height of the ground and a log line, where the 2 cm on Kerbin's surface do not count, may read a place this way.
        [Fact]
        public void NoPlaceIsReadThroughTheRoundedConversion()
        {
            string root = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "..", "Source", "Parsek"));
            var read = new Regex(@"\.\s*(GetLatitude|GetLongitude|GetLatitudeAndLongitude)\s*\(");
            var ground = new Regex(@"(TerrainAltitude|SafeTerrain|ReadAltitude|ReadDroneFall)\([^;]*\.GetLatitude\(|ToString\(""F2""");
            var found = new List<string>();
            foreach (string file in Directory.GetFiles(root, "*.cs", SearchOption.AllDirectories))
            {
                string name = file.Substring(root.Length + 1).Replace('\\', '/');
                if (name.StartsWith("InGameTests/") || name.StartsWith("obj/") || name.StartsWith("bin/"))
                    continue;
                string code = SourceScanText.ReadCode(file);
                if (code.Contains(".GetL"))
                    found.AddRange(code.Split('\n').Where(l => read.IsMatch(l) && !ground.IsMatch(l)).Select(l => name + ": " + l.Trim()));
            }
            Assert.True(found.Count == 0, "Read the place with body.GetLatLonAlt, whose conversion is exact:\n" + string.Join("\n", found));
        }
    }
}
