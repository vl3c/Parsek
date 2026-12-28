using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>The pure half of the ghost sampler: its gate, the frames it writes and its lines.</summary>
    public class GhostSampleLogTests
    {
        private static DrawnGhostSample At(int frame, double ut, double lon, bool active = true, string body = "Kerbin", string id = "a", long cycle = 0)
            => new DrawnGhostSample
            {
                Frame = frame, LiveUT = ut, RowId = id, RecordingId = id, TreeId = "t", Cycle = cycle, DrawnUT = ut - 100.0, Body = body, BodyRadius = 600000.0,
                Latitude = 0.0, Longitude = lon, Altitude = 100000.0, Built = true, Active = active, VisibleParts = 3, AttachedParts = 4, Renderers = 5,
                IconMeters = double.NaN, NearMeters = double.NaN,
            };

        // One degree at 700 km from the centre is 12.2 km: 0.01 degrees a frame are 122 m.
        private const double Step = 0.01;

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData(" , ")]
        public void Unset_AsksForNothing(string value)
        {
            Assert.Null(GhostSampleLog.For(value));
            Assert.Null(GhostSampler.For(value));
        }

        [Fact]
        public void Follows_AllOrTheNamedTrees()
        {
            GhostSampleLog all = GhostSampleLog.For("all"), two = GhostSampleLog.For(" x, y ");
            Assert.True(all.Follows("anything"));
            Assert.Equal("all", all.Followed);
            Assert.True(two.Follows("x") && two.Follows("y"));
            Assert.False(two.Follows("z") || two.Follows(null));
        }

        [Fact]
        public void ASteadyGhost_IsWrittenOnTheStepsOnly()
        {
            GhostSampleLog log = GhostSampleLog.For("all");
            Assert.Equal("first", log.Take(At(1, 1.0, Step), false, out _));
            for (int n = 2; n < 50; n++)
                Assert.Null(log.Take(At(n, n, n * Step), false, out _));
            Assert.Equal("step", log.Take(At(50, 50.0, 50 * Step), true, out DrawnGhostSample? before));
            Assert.Null(before);
        }

        [Fact]
        public void AMeshSwitchedOffForOneFrame_IsWrittenWithTheFrameBefore()
        {
            GhostSampleLog log = GhostSampleLog.For("all");
            for (int n = 1; n < 10; n++)
                log.Take(At(n, n, n * Step), false, out _);
            Assert.Equal("shown", log.Take(At(10, 10.0, 10 * Step, active: false), false, out DrawnGhostSample? before));
            Assert.Equal(9, before.Value.Frame);
            // The frame before is in the file already.
            Assert.Equal("shown", log.Take(At(11, 11.0, 11 * Step), false, out before));
            Assert.Null(before);
        }

        [Fact]
        public void AJumpOfAKilometre_IsWritten_AWarpStepIsNot()
        {
            GhostSampleLog log = GhostSampleLog.For("all");
            for (int n = 1; n < 10; n++)
                log.Take(At(n, n, n * Step), false, out _);
            // A longer frame carries it further, for its time as far as before.
            Assert.Null(log.Take(At(10, 19.0, 19 * Step), false, out _));
            Assert.Equal("jump", log.Take(At(11, 20.0, 20 * Step + 0.09), false, out DrawnGhostSample? before));
            Assert.Equal(10, before.Value.Frame);
        }

        [Fact]
        public void AJumpInAPausedGame_IsWritten()
        {
            GhostSampleLog log = GhostSampleLog.For("all");
            log.Take(At(1, 1.0, Step), false, out _);
            log.Take(At(2, 2.0, 2 * Step), false, out _);
            Assert.Null(log.Take(At(3, 2.0, 2 * Step), false, out _));
            Assert.Equal("jump", log.Take(At(4, 2.0, 2 * Step + 0.09), false, out _));
        }

        [Fact]
        public void AnotherBody_AndAnotherCopy_AreChanges()
        {
            GhostSampleLog log = GhostSampleLog.For("all");
            log.Take(At(1, 1.0, 0.0), false, out _);
            Assert.Equal("body", log.Take(At(2, 2.0, 0.0, body: "Mun"), false, out _));
            Assert.Equal("first", log.Take(At(2, 2.0, 0.0, cycle: 1), false, out _));
        }

        [Fact]
        public void AGhostThatIsGone_IsHandedOutOnce()
        {
            GhostSampleLog log = GhostSampleLog.For("all");
            log.Take(At(1, 1.0, 0.0), false, out _);
            log.Take(At(1, 1.0, 0.0, id: "b"), false, out _);
            Assert.Null(log.Gone(1));
            log.Take(At(2, 2.0, 0.0), false, out _);
            Assert.Equal("b", Assert.Single(log.Gone(2)).RowId);
            Assert.Null(log.Gone(2));
        }

        [Fact]
        public void AGhostThatChangesOnEveryFrame_DoesNotFillTheFile()
        {
            GhostSampleLog log = GhostSampleLog.For("all");
            int written = Enumerable.Range(1, 5000).Count(n => log.Take(At(n, n, 0.0, active: n % 2 == 0), false, out _) != null);
            Assert.Equal(GhostSampleLog.MaxChangeLines, written);
            Assert.Equal("step", log.Take(At(5001, 5001.0, 0.0), true, out _));
        }

        [Fact]
        public void Lines_AreJsonWithPointsInEveryCulture()
        {
            CultureInfo had = Thread.CurrentThread.CurrentCulture;
            Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");
            try
            {
                DrawnGhostSample s = At(7, 1234.5, 12.25);
                s.RowId = "a#ship1";
                Assert.Equal("{\"k\":\"g\",\"n\":7,\"ut\":1234.500000,\"id\":\"a#ship1\",\"rec\":\"a\",\"tree\":\"t\",\"c\":0,\"rut\":1134.500000,\"body\":\"Kerbin\","
                    + "\"lat\":0.000000000,\"lon\":12.250000000,\"alt\":100000.000,\"org\":0,\"built\":1,\"on\":1,\"parts\":3,\"of\":4,\"rend\":5,\"seen\":0,\"why\":\"step\"}",
                    GhostSampleLog.GhostLine(s, "step"));
                Assert.Equal("{\"k\":\"x\",\"a\":\"q\\\"\\\\\\u000a\\u0219\",\"b\":null,\"c\":null}",
                    new GhostSampleLog.Line("x").Put("a", "q\"\\\n\u0219").Put("b", null).Put("c", double.NaN, "F1").End());
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = had;
            }
        }

        // catches: the player's own ship written as the place of a ghost whose mesh is off (first flight of CLG-4: a stage in orbit
        // read 90 degrees around the planet within one frame when its watch ended).
        [Fact]
        public void AGhostWithNoMeshInTheScene_HasNoPlace()
        {
            string line = GhostSampleLog.GhostLine(At(7, 1234.5, 12.25, active: false), "shown");
            Assert.Contains("\"body\":\"Kerbin\",\"built\":1,\"on\":0,", line);
            Assert.DoesNotContain("\"lat\"", line);
            Assert.DoesNotContain("\"org\"", line);
        }

        [Fact]
        public void TheSampler_ReadsAfterEveryWriterOfTheFrame()
        {
            string text = SourceTextCache.ReadAllText(Path.Combine(FixtureCorpus.RepoRoot(), "Source", "Parsek", "Controllers", "ParsekFlight.cs"));
            int from = text.IndexOf("void LateUpdate()", StringComparison.Ordinal);
            string body = text.Substring(from, text.IndexOf("private void OnCameraPreCull", from, StringComparison.Ordinal) - from);
            int at = body.IndexOf("ghostSampler?.Sample(this);", StringComparison.Ordinal);
            Assert.True(at > 0);
            foreach (string writer in new[] { "PlaybackHost.ReapplyGhostsAtLateUpdate(", "rivalLane?.ReapplyAtLateUpdate()", "UpdateWatchCamera()", "SampleScreenMarkers()" })
                Assert.InRange(body.IndexOf(writer, StringComparison.Ordinal), 1, at);

            string host = SourceTextCache.ReadAllText(Path.Combine(FixtureCorpus.RepoRoot(), "Source", "Parsek", "Controllers", "ParsekFlightPlaybackHost.cs"));
            int reapply = host.IndexOf("void ReapplyGhostsAtLateUpdate(", StringComparison.Ordinal);
            Assert.True(reapply > 0);
            string reapplied = host.Substring(reapply, host.IndexOf("ghostLateUpdateReapplyFrame = ", reapply, StringComparison.Ordinal) - reapply);
            Assert.InRange(reapplied.IndexOf("ApplyGhostPosEntries(", StringComparison.Ordinal), 1, reapplied.IndexOf("ClampGhostsToTerrain(", StringComparison.Ordinal));
        }
    }
}
