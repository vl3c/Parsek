using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// FLOWN-SHIP-LOWERED-IN-WARP-REPLAYS-THE-OLD-ORBIT: a mod that gives the flown ship another
    /// orbit during time warp. The comparison itself is <see cref="MovedOrbit"/>
    /// (<c>BackgroundRecorderTests.WasMoved_AnotherPlaceOrSpeedOnly</c>); these cells drive the
    /// recorder's cut without a vessel.
    /// </summary>
    [Collection("Sequential")]
    public class FlightRecorderMovedOrbitTests : IDisposable
    {
        private static readonly Quaternion Attitude = new Quaternion(0.1f, 0.2f, 0.3f, 0.9f);
        private readonly List<string> logLines = new List<string>();
        private readonly FlightRecorder recorder;

        public FlightRecorderMovedOrbitTests()
        {
            RecordingStore.SuppressLogging = true;
            ParsekLog.ResetTestOverrides();
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            RecordingStore.ResetForTesting();
            recorder = new FlightRecorder();
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.ResetForTesting();
        }

        private static OrbitSegment Seg(double startUT, double sma, Quaternion attitude, Vector3 spin)
        {
            return new OrbitSegment
            {
                startUT = startUT,
                endUT = startUT,
                semiMajorAxis = sma,
                eccentricity = 0.01,
                epoch = 100.0,
                bodyName = "Kerbin",
                orbitalFrameRotation = attitude,
                angularVelocity = spin,
            };
        }

        private void Coast(OrbitSegment open)
        {
            recorder.StartNewTrackSection(SegmentEnvironment.ExoBallistic, ReferenceFrame.OrbitalCheckpoint,
                open.startUT, TrackSectionSource.Checkpoint);
            recorder.SetOnRailsStateForTesting(true, open);
        }

        // catches: the lowered ship replayed on the first orbit until the warp ends, a hole or an
        // overlap at the cut, and a replay that turns the ship at every cut.
        [Fact]
        public void EachStepDown_CutsTheCoast_WithoutAHoleOrATurn()
        {
            Coast(Seg(100.0, 700000.0, Attitude, Vector3.zero));
            recorder.ApplyMovedOrbit(Seg(400.0, 699800.0, default(Quaternion), Vector3.zero),
                SegmentEnvironment.ExoBallistic, 210.0);
            recorder.ApplyMovedOrbit(Seg(900.0, 699600.0, default(Quaternion), Vector3.zero),
                SegmentEnvironment.ExoBallistic, 215.0);
            // The third cut closes the second step's segment.
            recorder.ApplyMovedOrbit(Seg(950.0, 699400.0, default(Quaternion), Vector3.zero),
                SegmentEnvironment.ExoBallistic, 215.0);

            Assert.Equal(new[] { 100.0, 400.0, 900.0 }, recorder.OrbitSegments.Select(s => s.startUT));
            Assert.Equal(new[] { 400.0, 900.0, 950.0 }, recorder.OrbitSegments.Select(s => s.endUT));
            Assert.Equal(new[] { 700000.0, 699800.0, 699600.0 }, recorder.OrbitSegments.Select(s => s.semiMajorAxis));
            Assert.All(recorder.OrbitSegments, s => Assert.Equal(Attitude, s.orbitalFrameRotation));

            Assert.Equal(3, recorder.TrackSections.Count);
            for (int i = 0; i < 3; i++)
            {
                TrackSection section = recorder.TrackSections[i];
                Assert.Equal(ReferenceFrame.OrbitalCheckpoint, section.referenceFrame);
                Assert.Equal(recorder.OrbitSegments[i].startUT, section.startUT);
                Assert.Equal(recorder.OrbitSegments[i].endUT, section.endUT);
                Assert.Single(section.checkpoints);
            }
            Assert.True(recorder.IsOnRailsForTesting);
            Assert.Contains(logLines, l => l.Contains("[INFO][Recorder] Orbit changed on rails, not by stock: segment cut")
                && l.Contains("sma=700000.0->699800.0 missM=210 UT=400.00"));
        }

        // catches: a spinning ship (its attitude is rebuilt from the segment's start) that snaps
        // back to its first attitude at the cut, or stops spinning there.
        [Fact]
        public void ASpinningShip_TakesTheNewAttitude_AndKeepsItsSpin()
        {
            var spin = new Vector3(0f, 0.5f, 0f);
            var now = new Quaternion(0.7f, 0f, 0f, 0.7f);
            Coast(Seg(100.0, 700000.0, Attitude, spin));
            recorder.ApplyMovedOrbit(Seg(400.0, 699800.0, now, Vector3.zero), SegmentEnvironment.ExoBallistic, 210.0);
            recorder.ApplyMovedOrbit(Seg(500.0, 699600.0, now, Vector3.zero), SegmentEnvironment.ExoBallistic, 210.0);

            Assert.Equal(now, recorder.OrbitSegments[1].orbitalFrameRotation);
            Assert.Equal(spin, recorder.OrbitSegments[1].angularVelocity);
        }

        [Fact]
        public void ACutAtTheSegmentsOwnStart_WritesNothing()
        {
            Coast(Seg(100.0, 700000.0, Attitude, Vector3.zero));
            recorder.ApplyMovedOrbit(Seg(100.0, 699800.0, Attitude, Vector3.zero), SegmentEnvironment.ExoBallistic, 210.0);
            Assert.Empty(recorder.OrbitSegments);
            Assert.Empty(recorder.TrackSections);
        }

        // catches: the look taken out of the on-rails half of the recorder's frame.
        [Fact]
        public void TheRecordersFrame_Looks()
        {
            Assert.Contains("RecaptureMovedOnRailsOrbit", ILCallSet.CalledMethodNames(
                ILCallSet.Method(typeof(FlightRecorder), "OnPhysicsFrame"), n => true));
        }
    }
}
