using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// todo WARP-STANDING-SHIP-POINT-PER-STEP: a landed ship in time warp keeps two points for its
    /// stay (<see cref="StandingShip"/>), takes no backup snapshot and works out no new ending.
    /// </summary>
    [Collection("Sequential")]
    public class StandingShipRecordingTests : IDisposable
    {
        private const double MinmusRadius = 60000.0;
        private readonly List<string> logLines = new List<string>();
        private readonly FlightRecorder recorder;

        public StandingShipRecordingTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            recorder = new FlightRecorder();
        }

        public void Dispose()
        {
            RecordingStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        /// <summary>The miner's own numbers in the 1000x stretch of the 2026-12-31 playtest.</summary>
        private static TrajectoryPoint Pt(double ut, double lat = -4.7069879909258656, double alt = 4.9824782321593375)
            => new TrajectoryPoint
            {
                ut = ut,
                latitude = lat,
                longitude = -7.7241047230636131,
                altitude = alt,
                rotation = new Quaternion(-0.469654739f, -0.4986942f, 0.5661041f, -0.4585354f),
                velocity = new Vector3(-9.079118f, 0f, 2.016641f),
                bodyName = "Minmus",
                funds = 2804805.7401428223,
                science = 159.0092f,
                reputation = 240.946152f,
                recordedGroundClearance = double.NaN,
            };

        /// <summary>What <c>OnPhysicsFrame</c> does with a sample of a ship standing on rails.</summary>
        private void Sample(TrajectoryPoint p)
        {
            if (!recorder.TryMoveStandingPointOn(p, MinmusRadius))
                recorder.CommitPackedPointForTesting(p);
        }

        private List<TrajectoryPoint> Frames => recorder.CurrentTrackSectionForTesting.frames;

        [Fact]
        public void HoursAt1000x_AreTwoPoints_AndTheListsAgree()
        {
            recorder.StartNewTrackSection(SegmentEnvironment.SurfaceStationary, ReferenceFrame.Absolute, 1000.0);
            for (int i = 0; i < 11669; i++)
            {
                TrajectoryPoint p = Pt(1000.0 + 20.0 * i);
                if (i % 500 == 0) p.velocity.z = 2.01664281f; // the last digit turns now and then
                Sample(p);
            }

            double end = 1000.0 + 20.0 * 11668;
            Assert.Equal(new[] { 1000.0, end }, Frames.Select(f => f.ut));
            Assert.Equal(new[] { 1000.0, end }, recorder.Recording.Select(f => f.ut));
            Assert.Equal(end, recorder.LastRecordedUT);
            Assert.Contains(logLines, l => l.Contains("[Recorder]") && l.Contains("Standing on rails: last point moved on"));

            recorder.CloseCurrentTrackSection(end);
            Assert.Contains(logLines, l => l.Contains("TrackSection closed:") && l.Contains("frames=2 ")
                && l.Contains("warpRuns=rails:2:1000.000-234360.000"));
            Assert.DoesNotContain(logLines, l => l.Contains("[WARN]"));
        }

        [Fact]
        public void ShipThatMoves_TurnsOrDrifts_GetsItsPoints()
        {
            recorder.StartNewTrackSection(SegmentEnvironment.SurfaceStationary, ReferenceFrame.Absolute, 1000.0);
            for (int i = 0; i < 5; i++) Sample(Pt(1000.0 + i));
            Assert.Equal(2, Frames.Count);

            Sample(Pt(1005.0, alt: 5.1));
            Assert.Equal(new[] { 1000.0, 1004.0, 1005.0 }, Frames.Select(f => f.ut));

            TrajectoryPoint turned = Pt(1006.0, alt: 5.1);
            turned.rotation.x += 0.001f;
            Sample(turned);
            Assert.Equal(4, Frames.Count);

            // 2 mm a step: no single step is a move, the whole of it is.
            double metersPerDegree = Math.PI / 180.0 * MinmusRadius;
            for (int i = 0; i < 100; i++) Sample(Pt(1010.0 + i, lat: -4.7 + i * 0.002 / metersPerDegree));
            Assert.InRange(Frames.Count, 20, 60);
        }

        [Theory]
        [InlineData("funds")]
        [InlineData("science")]
        [InlineData("reputation")]
        [InlineData("flags")]
        [InlineData("body")]
        [InlineData("earlier")]
        public void SampleThatSaysSomethingNew_KeepsItsOwnPoint(string what)
        {
            TrajectoryPoint next = Pt(1040.0);
            Assert.True(StandingShip.CanMoveOn(Pt(1000.0), Pt(1020.0), next, MinmusRadius));
            switch (what)
            {
                case "funds": next.funds += 1.0; break;
                case "science": next.science += 1f; break;
                case "reputation": next.reputation += 1f; break;
                case "flags": next.flags = 1; break;
                case "body": next.bodyName = "Mun"; break;
                case "earlier": next.ut = 1020.0; break;
            }
            Assert.False(StandingShip.CanMoveOn(Pt(1000.0), Pt(1020.0), next, MinmusRadius));
        }

        [Fact]
        public void PoolsThatChangedInTheLastPoint_StayDatedThere()
        {
            TrajectoryPoint last = Pt(1020.0), next = Pt(1040.0);
            last.funds = next.funds = 5.0;
            Assert.False(StandingShip.CanMoveOn(Pt(1000.0), last, next, MinmusRadius));
        }

        [Fact]
        public void LongitudeAcrossTheDateLine_IsTheSamePlace()
        {
            TrajectoryPoint a = Pt(1.0), b = Pt(2.0);
            a.longitude = 180.0;
            b.longitude = -180.0;
            Assert.True(StandingShip.SamePose(a, b, MinmusRadius));
        }

        [Fact]
        public void PointsFromBeforeWarp_AreNotMoved()
        {
            // A ship that stood at 1x has its points there; the stay on rails gets its own.
            recorder.StartNewTrackSection(SegmentEnvironment.SurfaceStationary, ReferenceFrame.Absolute, 1000.0);
            recorder.CommitRecordedPointForTesting(Pt(1000.0));
            recorder.CommitRecordedPointForTesting(Pt(1003.0));
            for (int i = 1; i <= 50; i++) Sample(Pt(1003.0 + 20.0 * i));
            Assert.Equal(new[] { 1000.0, 1003.0, 2003.0 }, Frames.Select(f => f.ut));
        }

        [Fact]
        public void AfterASave_TheStayGoesOnInTheNewSection()
        {
            recorder.StartNewTrackSection(SegmentEnvironment.SurfaceStationary, ReferenceFrame.Absolute, 1000.0);
            for (int i = 0; i < 10; i++) Sample(Pt(1000.0 + 20.0 * i));
            recorder.CheckpointOpenTrackSectionForSerialization(1185.0);
            recorder.Recording.Clear();
            for (int i = 10; i < 100; i++) Sample(Pt(1000.0 + 20.0 * i));

            Assert.Equal(1180.0, Frames[0].ut);
            Assert.Equal(2980.0, Frames.Last().ut);
            Assert.InRange(Frames.Count, 2, 3);
            Assert.Equal(2980.0, recorder.Recording.Last().ut);
            Assert.InRange(recorder.Recording.Count, 1, 2);
        }

        [Fact]
        public void WarpRunningDown_ReadsAsRails_NotAsSparseSampling()
        {
            // The warp index is back at 0 while the last steps still take 20 s; the ship is packed.
            recorder.StartNewTrackSection(SegmentEnvironment.SurfaceStationary, ReferenceFrame.Absolute, 1000.0);
            for (int i = 0; i < 5; i++) recorder.CommitPackedPointForTesting(Pt(1000.0 + 20.0 * i, alt: 5.0 + i));
            recorder.CloseCurrentTrackSection(1080.0);
            Assert.DoesNotContain(logLines, l => l.Contains("sparse sampling") && l.Contains("[WARN]"));
            Assert.Contains(logLines, l => l.Contains("largeGapsOffRails=0"));
        }

        [Theory]
        [InlineData(true, Vessel.Situations.LANDED, true)]
        [InlineData(true, Vessel.Situations.SPLASHED, true)]
        [InlineData(true, Vessel.Situations.PRELAUNCH, true)]
        [InlineData(false, Vessel.Situations.LANDED, false)]
        [InlineData(true, Vessel.Situations.FLYING, false)]
        [InlineData(true, Vessel.Situations.ORBITING, false)]
        public void OnRails_IsAPackedShipOnTheSurface(bool packed, Vessel.Situations situation, bool expected)
            => Assert.Equal(expected, StandingShip.OnRails(packed, situation));

        [Fact]
        public void BackupSnapshot_NotTakenAgainWhilePacked_AndAtOnceAfter()
        {
            Assert.False(FlightRecorder.ShouldRefreshSnapshot(100.0, 5000.0, 10.0, force: false, packed: true));
            Assert.True(FlightRecorder.ShouldRefreshSnapshot(100.0, 5000.0, 10.0, force: false, packed: false));
            Assert.True(FlightRecorder.ShouldRefreshSnapshot(double.MinValue, 5000.0, 10.0, force: false, packed: true));
            Assert.True(FlightRecorder.ShouldRefreshSnapshot(100.0, 101.0, 10.0, force: true, packed: true));
        }

        [Theory]
        [InlineData(true, TerminalState.Landed, false, false)]
        [InlineData(true, TerminalState.Splashed, false, false)]
        [InlineData(true, TerminalState.Landed, true, true)]
        [InlineData(true, TerminalState.Destroyed, false, true)]
        [InlineData(false, TerminalState.Landed, false, true)]
        public void Ending_IsWorkedOutAgain_OnlyWhereItCanChange(
            bool packed, TerminalState terminal, bool failed, bool expected)
        {
            var cache = new RecordingFinalizationCache { Status = failed ? FinalizationCacheStatus.Failed : FinalizationCacheStatus.Fresh, TerminalState = terminal };
            Assert.Equal(expected, FlightRecorder.RequiresPeriodicFinalizationRefresh(
                false, true, packed, Vessel.Situations.LANDED, cache));
            Assert.True(FlightRecorder.RequiresPeriodicFinalizationRefresh(
                false, false, packed, Vessel.Situations.LANDED, null));
        }

        /// <summary>A drill that stops in the middle of the warp: the commit's cut comes 10 s after
        /// it, not at the last sample before the ship went into warp. Seen at once, or written
        /// hours later with its own date (a part state that was held).</summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void CommitCutsTheIdleTail_WhereTheLastThingHappened_NotWhereTheStayBegan(bool datedBack)
        {
            const double stopUT = 12000.0;
            recorder.StartNewTrackSection(SegmentEnvironment.SurfaceStationary, ReferenceFrame.Absolute, 940.0);
            for (double t = 940.0; t < 1000.0; t += 3.0) recorder.CommitPackedPointForTesting(Pt(t));
            recorder.PartEvents.Add(new PartEvent
            { ut = 950.0, partPersistentId = 5u, eventType = PartEventType.ConverterActivated });
            for (double t = 1000.0; t <= 30000.0; t += 20.0)
            {
                if (t == (datedBack ? 22000.0 : stopUT))
                    recorder.PartEvents.Add(new PartEvent
                    { ut = stopUT, partPersistentId = 5u, eventType = PartEventType.ConverterDeactivated });
                Sample(Pt(t));
            }
            Assert.Equal(Frames.Select(f => f.ut), recorder.Recording.Select(f => f.ut));
            Assert.Equal(Frames.Select(f => f.ut).OrderBy(t => t), Frames.Select(f => f.ut));
            Assert.InRange(Frames.Count, 22, 26);
            recorder.CloseCurrentTrackSection(30000.0);

            var rec = new Recording { RecordingId = "miner", TerminalStateValue = TerminalState.Landed };
            rec.Points.AddRange(recorder.Recording);
            rec.TrackSections.AddRange(recorder.TrackSections);
            rec.PartEvents.AddRange(recorder.PartEvents);

            Assert.True(RecordingOptimizer.TrimBoringTail(rec, new List<Recording> { rec }));

            Assert.Equal(stopUT + 10.0, rec.EndUT);
            Assert.Equal(2, rec.PartEvents.Count);
            TrackSection kept = Assert.Single(rec.TrackSections);
            Assert.Equal(stopUT + 10.0, kept.endUT);
            Assert.Equal(Pt(0.0).latitude, kept.frames.Last().latitude);
            Assert.False(RecordingOptimizer.TrimBoringTail(rec, new List<Recording> { rec }));
        }
    }
}
