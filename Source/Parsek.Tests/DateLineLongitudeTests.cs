using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// REC4-3 (DATE-LINE-LONGITUDE-AVERAGED): a point between two body-fixed samples on either
    /// side of longitude 180 stays near 180, never on the far side of the body.
    /// </summary>
    [Collection("Sequential")]
    public class DateLineLongitudeTests : IDisposable
    {
        public DateLineLongitudeTests() { ParsekLog.SuppressLogging = true; }
        public void Dispose() => ParsekLog.ResetTestOverrides();

        private static TrajectoryPoint Pt(double ut, double lon) => new TrajectoryPoint
        {
            ut = ut, latitude = 1.0, longitude = lon, altitude = 1000.0, bodyName = "Mun",
            rotation = new Quaternion(0f, 0f, 0f, 1f), velocity = new Vector3(1f, 0f, 0f)
        };

        private static void AssertNearDateLine(double lon) => Assert.True(Math.Abs(lon) > 179.0,
            "lon=" + lon.ToString("R", CultureInfo.InvariantCulture));

        private static TrackSection Section(double a, double b, params TrajectoryPoint[] f) => new TrackSection
        {
            environment = SegmentEnvironment.ExoBallistic, referenceFrame = ReferenceFrame.Absolute,
            source = TrackSectionSource.Active, startUT = a, endUT = b, frames = f.ToList(), sampleRateHz = 1f,
        };

        [Fact]
        public void MapPlacement()
        {
            var samples = new List<TrajectoryPoint> { Pt(100, 179.7), Pt(110, -179.7) };
            int cached = 0;
            var plan = GhostMapPlacementResolver.PlanFromSamples(
                samples, null, 105.0, ref cached, GhostMapPlacementResolver.SampleFrames.FlatPoints);
            AssertNearDateLine(plan.Sampled.longitude);
        }

        [Fact]
        public void MergeSeamPoint()
        {
            MethodInfo m = typeof(SessionMerger).GetMethod("TryBuildBoundarySeamPoint",
                BindingFlags.Static | BindingFlags.NonPublic);
            var args = new object[]
            {
                Section(100, 120, Pt(110, 179.0), Pt(118, 179.7)),
                Section(120, 140, Pt(122, -179.7), Pt(130, -179.0)), 120.0, null, null
            };
            Assert.True((bool)m.Invoke(null, args));
            AssertNearDateLine(((TrajectoryPoint)args[3]).longitude);
        }

        [Fact]
        public void TailTrimPoint()
        {
            MethodInfo m = typeof(RecordingOptimizer).GetMethod("InterpolateCheckpointFrame",
                BindingFlags.Static | BindingFlags.NonPublic);
            var p = (TrajectoryPoint)m.Invoke(null, new object[] { Pt(100, -179.7), Pt(110, 179.7), 104.0 });
            AssertNearDateLine(p.longitude);
        }

        [Fact]
        public void ParachuteDescentPoint()
        {
            TrajectoryPoint? p = ParachuteDescentPlanner.EvaluateAt(
                new List<TrajectoryPoint> { Pt(100, 179.7), Pt(110, -179.7) }, 106.0);
            AssertNearDateLine(p.Value.longitude);
        }

        [Fact]
        public void SpawnWalkback()
        {
            var asked = new List<double>();
            var result = SpawnCollisionDetector.WalkbackAlongTrajectorySubdivided(
                new List<TrajectoryPoint> { Pt(100, 179.98), Pt(110, -179.98) }, 200000.0, 10f,
                (lat, lon, alt) => { asked.Add(lon); return new Vector3d(lon, lat, alt); },
                pos => asked.Count < 4);
            Assert.True(result.found);
            Assert.All(asked, AssertNearDateLine);
            AssertNearDateLine(result.lon);
        }
    }
}
