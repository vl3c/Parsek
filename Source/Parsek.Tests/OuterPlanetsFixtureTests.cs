using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Parsek;
using Parsek.InGameTests;
using Parsek.Tests.Generators;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Headless guards for the <c>outer-planets</c> preset behind lane
    /// <c>OPM-1-outer-planets-replays</c> (<see cref="OuterPlanetsFixture"/>): the shape each view
    /// of the lane needs, and the spec's clock and names against the fixture's. The body numbers
    /// themselves are offline guesses only the running game can confirm (the lane's first cell).
    /// </summary>
    [Collection("Sequential")]
    public class OuterPlanetsFixtureTests : IDisposable
    {
        private const string SpecFile = "OPM-1-outer-planets-replays.toml";

        public OuterPlanetsFixtureTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = _ => { };
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
        }

        private static Recording Materialize(OuterPlanetsReplayPreset.Entry e)
            => SyntheticRecordingTests.MaterializeSpawnSafetyRecording(
                OuterPlanetsFixture.BuildRecording(e, OuterPlanetsFixture.HostSaveUT), e.RecordingId);

        private static OuterPlanetsReplayPreset.Entry Entry(string id)
            => OuterPlanetsReplayPreset.Entries.Single(e => e.RecordingId == id);

        private static string Spec()
        {
            string root = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                "..", "..", "..", "..", ".."));
            return File.ReadAllText(Path.Combine(root, "harness", "scenarios", SpecFile));
        }

        [Fact]
        public void Table_CoversTheTwoPlanetsAndTheMoon()
        {
            Assert.Equal(new[] { "Sarnus", "Urlum", "Eeloo" },
                OuterPlanetsReplayPreset.Entries.Select(e => e.BodyName).ToArray());
            Assert.Equal("Sarnus", Entry(OuterPlanetsReplayPreset.EelooRecordingId).ParentName);
            Assert.Equal(3, OuterPlanetsReplayPreset.Entries.Select(e => e.RecordingId).Distinct().Count());
        }

        [Fact]
        public void EveryRecording_IsOneOrbitAroundItsBody_AndTheSamplesSitOnIt()
        {
            foreach (OuterPlanetsReplayPreset.Entry e in OuterPlanetsReplayPreset.Entries)
            {
                Recording rec = Materialize(e);
                Assert.Equal(OuterPlanetsFixture.HostSaveUT + 15.0, rec.StartUT, 6);
                Assert.Equal(rec.StartUT + e.DurationSeconds, rec.EndUT, 6);
                Assert.False(rec.LoopPlayback);
                Assert.Null(rec.VesselSnapshot);
                Assert.NotNull(rec.GhostVisualSnapshot);
                Assert.Equal(TerminalState.Orbiting, rec.TerminalStateValue);

                OrbitSegment seg = Assert.Single(rec.OrbitSegments);
                Assert.Equal(e.BodyName, seg.bodyName);
                Assert.Equal(e.SemiMajorAxis, seg.semiMajorAxis, 3);
                Assert.Equal(e.BodyName, rec.TerminalOrbitBody);

                // Periapsis over the pole at the segment's start: latitude 90 on any body, at any
                // rotation, and the altitude is the orbit's size less the radius.
                Assert.Equal(90.0, seg.inclination, 9);
                Assert.Equal(90.0, seg.argumentOfPeriapsis, 9);
                Assert.Equal(0.0, seg.meanAnomalyAtEpoch, 9);
                Assert.Equal(seg.startUT, seg.epoch, 9);
                Assert.Equal(2, rec.Points.Count);
                Assert.Equal(seg.startUT, rec.Points[1].ut, 9);
                foreach (TrajectoryPoint p in rec.Points)
                {
                    Assert.Equal(e.BodyName, p.bodyName);
                    Assert.Equal(90.0, p.latitude, 9);
                    Assert.Equal(e.SemiMajorAxis - e.OfflineRadius, p.altitude, 3);
                    Assert.True(p.altitude > 0.0);
                }
            }
        }

        // The load gives the segment its checkpoint section and runs the tail trim, which would cut
        // a boring orbit back to the samples without the event at its end.
        [Fact]
        public void EveryRecording_KeepsItsOrbitThroughTheLoad()
        {
            foreach (OuterPlanetsReplayPreset.Entry e in OuterPlanetsReplayPreset.Entries)
            {
                Recording rec = Materialize(e);
                double end = rec.EndUT;
                OrbitSegmentCheckpointBridge.EnsureCheckpointSectionsForTopLevelOrbitSegments(
                    rec, markDirty: false);
                Assert.NotEmpty(rec.TrackSections);
                Assert.False(RecordingOptimizer.TrimBoringTail(rec, new List<Recording> { rec }));
                Assert.Equal(end, rec.EndUT, 6);
                Assert.Single(rec.OrbitSegments);
            }
        }

        [Fact]
        public void OnlyTheSarnusRecording_HasALaunchSave_AndTheRewatchStartsAfterItsClock()
        {
            foreach (OuterPlanetsReplayPreset.Entry e in OuterPlanetsReplayPreset.Entries)
                Assert.Equal(e.RecordingId == OuterPlanetsReplayPreset.SarnusRecordingId
                        ? OuterPlanetsFixture.SarnusRewindSave : null,
                    OuterPlanetsFixture.BuildRecording(e, OuterPlanetsFixture.HostSaveUT).GetRewindSaveFileName());

            double root = Materialize(Entry(OuterPlanetsReplayPreset.SarnusRecordingId)).StartUT;
            Assert.True(RewatchDecisions.CountdownUT(root) >= OuterPlanetsFixture.HostSaveUT);
        }

        [Fact]
        public void Spec_ClocksAndNamesAreTheFixtures()
        {
            string spec = Spec();
            Assert.Contains("instanceProfile = \"modded-planets\"", spec);
            Assert.Contains("injectedRecordings = \"outer-planets\"", spec);
            Assert.Contains("fixtures/saves/gloops-airshow", spec);
            Assert.Contains("tree = \"tree-" + OuterPlanetsReplayPreset.SarnusRecordingId + "\"", spec);
            Assert.Contains("rec = \"" + OuterPlanetsReplayPreset.UrlumRecordingId + "\"", spec);
            Assert.Contains("rec = \"" + OuterPlanetsReplayPreset.EelooRecordingId + "\"", spec);

            List<double> warps = Regex.Matches(spec, @"\n\s*\{ cmd = ""WarpToUT"",\s*args = \{ ut = ""([0-9.]+)""")
                .Cast<Match>()
                .Select(m => double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture))
                .ToList();
            Assert.Equal(2, warps.Count);
            Recording sarnus = Materialize(Entry(OuterPlanetsReplayPreset.SarnusRecordingId));
            Recording eeloo = Materialize(Entry(OuterPlanetsReplayPreset.EelooRecordingId));
            // The first wait lands inside every window; the flight views and the Tracking Station
            // cells have the rest of the Sarnus window; the second lands past its end only.
            Assert.InRange(warps[0], sarnus.StartUT + 2.0, sarnus.StartUT + 60.0);
            Assert.True(warps[1] > sarnus.EndUT && warps[1] < eeloo.EndUT - 10000.0);
        }
    }
}
