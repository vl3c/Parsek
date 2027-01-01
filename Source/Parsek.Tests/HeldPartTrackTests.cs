using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The part an EVA kerbal holds while placing it (HeldPartTrack, design
    /// docs/parsek-flight-recorder-design.md section 4.14): the details codec, the recorder's
    /// sampling decision, the playback evaluation, the split seed and the event-type classifiers.
    /// </summary>
    [Collection("Sequential")]
    public class HeldPartTrackTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public HeldPartTrackTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
        }

        private static Quaternion Yaw(float degrees)
        {
            double r = degrees * Math.PI / 180.0 / 2.0;
            return new Quaternion(0f, (float)Math.Sin(r), 0f, (float)Math.Cos(r));
        }

        private static SegmentEvent Pose(double ut, string part, Vector3 pos, Quaternion rot,
            string variant = null, string src = HeldPartTrack.SourceInventory)
        {
            return HeldPartTrack.BuildPoseEvent(ut, part, variant, src, pos, rot);
        }

        private static List<HeldPartSample> Samples(params SegmentEvent[] events)
        {
            return HeldPartTrack.ReadSamples(new List<SegmentEvent>(events), out _, out _);
        }

        // ------------------------------------------------------------------ codec

        [Fact]
        public void PoseDetails_RoundTrip_PartVariantSourcePose()
        {
            var pos = new Vector3(0.12345f, -0.5f, 1.75f);
            Quaternion rot = Yaw(37f);
            string d = HeldPartTrack.FormatPose("DeployedSeismicSensor", "Dark;odd=name", "inventory", pos, rot);

            Assert.True(HeldPartTrack.TryParsePose(d, out string part, out string variant, out string src,
                out Vector3 p, out Quaternion q));
            Assert.Equal("DeployedSeismicSensor", part);
            Assert.Equal("Dark;odd=name", variant);
            Assert.Equal("inventory", src);
            Assert.Equal((double)(pos.x), (double)(p.x), 4);
            Assert.Equal((double)(pos.y), (double)(p.y), 4);
            Assert.Equal((double)(pos.z), (double)(p.z), 4);
            Assert.True(HeldPartTrack.AngleDegrees(rot, q) < 0.01f);
        }

        [Fact]
        public void PoseDetails_AreInvariantCulture()
        {
            CultureInfo prior = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = new CultureInfo("de-DE");
                string d = HeldPartTrack.FormatPose("p", null, "inventory", new Vector3(1.5f, 0f, 0f), Quaternion.identity);
                Assert.Contains("pos=1.5,0,0", d);
                Assert.True(HeldPartTrack.TryParsePose(d, out _, out string variant, out _, out Vector3 p, out _));
                Assert.Null(variant);
                Assert.Equal(1.5f, p.x);
            }
            finally
            {
                CultureInfo.CurrentCulture = prior;
            }
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("part=;src=inventory;pos=0,0,0;rot=0,0,0,1;variant=")]
        [InlineData("part=x;src=inventory;pos=0,0;rot=0,0,0,1;variant=")]
        [InlineData("part=x;src=inventory;pos=0,0,NaN;rot=0,0,0,1;variant=")]
        [InlineData("part=x;src=inventory;pos=0,0,0;rot=0,0,0,0;variant=")]
        [InlineData("part=x;src=inventory;rot=0,0,0,1")]
        public void PoseDetails_Unreadable_Refused(string details)
        {
            Assert.False(HeldPartTrack.TryParsePose(details, out _, out _, out _, out _, out _));
        }

        [Fact]
        public void ReadSamples_SkipsOtherTypesAndCountsUnreadable()
        {
            var events = new List<SegmentEvent>
            {
                new SegmentEvent { ut = 1, type = SegmentEventType.TimeJump, details = "x" },
                Pose(2, "a", Vector3.zero, Quaternion.identity),
                new SegmentEvent { ut = 3, type = SegmentEventType.HeldPartPose, details = "garbage" },
                HeldPartTrack.BuildReleaseEvent(4, "a"),
            };
            List<HeldPartSample> s = HeldPartTrack.ReadSamples(events, out int unreadable, out _);
            Assert.Equal(1, unreadable);
            Assert.Equal(2, s.Count);
            Assert.False(s[0].released);
            Assert.True(s[1].released);
            Assert.Equal("a", s[1].part);
            Assert.Null(HeldPartTrack.ReadSamples(new List<SegmentEvent>(), out _, out _));
        }

        [Theory]
        [InlineData(0.8f, 1.2f, -1f, true)]
        [InlineData(0f, 7.9f, 0f, true)]      // stock's 7 m and the margin
        [InlineData(0f, 8.1f, 0f, false)]
        [InlineData(-831.305f, -1085.522f, -107.967f, false)] // owner's playtest 2027-01-01
        public void IsWithinReach_StocksConstructionRange(float x, float y, float z, bool expected)
        {
            Assert.Equal(expected, HeldPartTrack.IsWithinReach(new Vector3(x, y, z), 7f));
        }

        [Fact]
        public void ReadSamples_SkipsAPoseFarFromTheKerbal_SoTheHoldStartsAtTheFirstNearOne()
        {
            var near = new Vector3(0.809f, 1.24f, -1.008f);
            var events = new List<SegmentEvent>
            {
                Pose(6.74, "ReleaseValve", new Vector3(-831.305f, -1085.522f, -107.967f), Quaternion.identity),
                Pose(6.86, "ReleaseValve", near, Quaternion.identity),
                HeldPartTrack.BuildReleaseEvent(25, "ReleaseValve"),
                Pose(26.80, "ReleaseValve", new Vector3(-821.656f, -1093.269f, -103.579f), Quaternion.identity),
                HeldPartTrack.BuildReleaseEvent(26.84, "ReleaseValve"),
            };
            List<HeldPartSample> s = HeldPartTrack.ReadSamples(events, out int unreadable, out int outOfReach);

            Assert.Equal(0, unreadable);
            Assert.Equal(2, outOfReach);
            Assert.False(HeldPartTrack.Evaluate(s, 6.80).held);
            HeldPartAtUT at = HeldPartTrack.Evaluate(s, 6.86);
            Assert.True(at.held);
            Assert.Equal(near, at.pos);
            Assert.False(HeldPartTrack.Evaluate(s, 26.82).held);
        }

        // ------------------------------------------------------------------ playback

        [Fact]
        public void Evaluate_NothingBeforeFirstSample_HeldUntilRelease_NothingAfter()
        {
            var a = new Vector3(0f, -0.4f, 1.2f);
            List<HeldPartSample> s = Samples(
                Pose(10, "DeployedSeismicSensor", a, Quaternion.identity),
                HeldPartTrack.BuildReleaseEvent(20, "DeployedSeismicSensor"));

            Assert.False(HeldPartTrack.Evaluate(s, 9.99).held);
            HeldPartAtUT at = HeldPartTrack.Evaluate(s, 15);
            Assert.True(at.held);
            Assert.Equal("DeployedSeismicSensor", at.part);
            Assert.Equal(a, at.pos);
            Assert.False(at.interpolated);
            Assert.Equal(10.0, at.sampleUT);
            Assert.False(HeldPartTrack.Evaluate(s, 20).held);
            Assert.False(HeldPartTrack.Evaluate(s, 99).held);
            Assert.False(HeldPartTrack.Evaluate(null, 15).held);
        }

        [Fact]
        public void Evaluate_EasesBetweenCloseSamples_HoldsAcrossALongGap()
        {
            List<HeldPartSample> s = Samples(
                Pose(10.0, "p", new Vector3(0f, 0f, 1f), Yaw(0f)),
                Pose(10.2, "p", new Vector3(0f, 0f, 2f), Yaw(20f)),
                Pose(15.0, "p", new Vector3(0f, 0f, 3f), Yaw(40f)));

            HeldPartAtUT mid = HeldPartTrack.Evaluate(s, 10.1);
            Assert.True(mid.interpolated);
            Assert.Equal((double)(1.5f), (double)(mid.pos.z), 3);
            Assert.InRange(HeldPartTrack.AngleDegrees(mid.rot, Yaw(10f)), 0f, 0.2f);

            // 10.2 -> 15.0 is longer than MaxInterpolationGapSeconds: the part stood still.
            HeldPartAtUT still = HeldPartTrack.Evaluate(s, 12.0);
            Assert.False(still.interpolated);
            Assert.Equal((double)(2f), (double)(still.pos.z), 3);
            Assert.Equal(3.0, (double)HeldPartTrack.Evaluate(s, 15.0).pos.z, 3);
        }

        [Fact]
        public void Evaluate_DoesNotEaseIntoAnotherPartOrAcrossARelease()
        {
            List<HeldPartSample> s = Samples(
                Pose(10.0, "a", new Vector3(0f, 0f, 1f), Quaternion.identity),
                HeldPartTrack.BuildReleaseEvent(10.1, "a"),
                Pose(10.1, "b", new Vector3(0f, 0f, 5f), Quaternion.identity),
                Pose(10.2, "c", new Vector3(0f, 0f, 9f), Quaternion.identity));

            HeldPartAtUT before = HeldPartTrack.Evaluate(s, 10.05);
            Assert.Equal("a", before.part);
            Assert.False(before.interpolated);
            Assert.Equal((double)(1f), (double)(before.pos.z), 3);

            // Release then pose at one UT: the later in list order wins, the new part.
            HeldPartAtUT switched = HeldPartTrack.Evaluate(s, 10.1);
            Assert.True(switched.held);
            Assert.Equal("b", switched.part);
            Assert.False(HeldPartTrack.Evaluate(s, 10.15).interpolated);
        }

        // ------------------------------------------------------------------ recording

        [Fact]
        public void Decide_StartPoseSwitchRelease()
        {
            var s = new HeldPartSamplerState();
            Assert.Equal(HeldPartDecision.None,
                HeldPartTrack.Decide(s, false, null, null, Vector3.zero, Quaternion.identity, 1));
            Assert.Equal(HeldPartDecision.Start,
                HeldPartTrack.Decide(s, true, "p", null, Vector3.zero, Quaternion.identity, 1));

            s = HeldPartTrack.AfterPose(s, true, "p", null, "inventory", Vector3.zero, Quaternion.identity, 1);
            Assert.True(s.holding);
            Assert.Equal(1, s.samples);
            Assert.Equal(1.0, s.holdStartUT);

            Assert.Equal(HeldPartDecision.Switch,
                HeldPartTrack.Decide(s, true, "q", null, Vector3.zero, Quaternion.identity, 1.02));
            Assert.Equal(HeldPartDecision.Switch,
                HeldPartTrack.Decide(s, true, "p", "Dark", Vector3.zero, Quaternion.identity, 1.02));
            Assert.Equal(HeldPartDecision.Release,
                HeldPartTrack.Decide(s, false, null, null, Vector3.zero, Quaternion.identity, 1.02));
            Assert.Equal(HeldPartDecision.Release,
                HeldPartTrack.Decide(s, true, null, null, Vector3.zero, Quaternion.identity, 1.02));
        }

        [Fact]
        public void Decide_PoseNeedsThresholdAndInterval_SettlesSmallChanges()
        {
            var s = HeldPartTrack.AfterPose(new HeldPartSamplerState(), true, "p", null, "inventory",
                Vector3.zero, Yaw(0f), 100.0);

            // Under the threshold and the settle interval: nothing.
            Assert.Equal(HeldPartDecision.None,
                HeldPartTrack.Decide(s, true, "p", null, new Vector3(0.01f, 0f, 0f), Yaw(1f), 100.5));
            // Past the threshold but inside the minimum interval: nothing yet.
            Assert.Equal(HeldPartDecision.None,
                HeldPartTrack.Decide(s, true, "p", null, new Vector3(0.1f, 0f, 0f), Yaw(0f), 100.05));
            // Past the threshold and the interval: a pose (position, then rotation).
            Assert.Equal(HeldPartDecision.Pose,
                HeldPartTrack.Decide(s, true, "p", null, new Vector3(0.1f, 0f, 0f), Yaw(0f), 100.1));
            Assert.Equal(HeldPartDecision.Pose,
                HeldPartTrack.Decide(s, true, "p", null, Vector3.zero, Yaw(4f), 100.1));
            // A small leftover change written once it has stood the settle interval.
            Assert.Equal(HeldPartDecision.Pose,
                HeldPartTrack.Decide(s, true, "p", null, new Vector3(0.01f, 0f, 0f), Yaw(0f), 101.0));
            // No change at all never writes.
            Assert.Equal(HeldPartDecision.None,
                HeldPartTrack.Decide(s, true, "p", null, Vector3.zero, Yaw(0f), 500.0));
        }

        [Fact]
        public void RecordedRotation_PlaysBackWithinTheThreshold()
        {
            // A placement preview turned at stock's 80 deg/s for 2 s, sampled every 0.02 s physics
            // frame; then the kerbal walks 3 s with it still. Playback at every frame stays within
            // the rotation threshold of the live pose, and the stream stays small.
            var events = new List<SegmentEvent>();
            var s = new HeldPartSamplerState();
            var truth = new List<KeyValuePair<double, Quaternion>>();
            for (int i = 0; i <= 250; i++)
            {
                double ut = 50.0 + i * 0.02;
                float deg = (float)Math.Min(160.0, i * 0.02 * 80.0);
                Quaternion rot = Yaw(deg);
                Vector3 pos = new Vector3(0f, -0.3f, 1.1f);
                truth.Add(new KeyValuePair<double, Quaternion>(ut, rot));
                HeldPartDecision d = HeldPartTrack.Decide(s, true, "p", null, pos, rot, ut);
                if (d == HeldPartDecision.Start || d == HeldPartDecision.Pose)
                {
                    events.Add(HeldPartTrack.BuildPoseEvent(ut, "p", null, "inventory", pos, rot));
                    s = HeldPartTrack.AfterPose(s, d == HeldPartDecision.Start, "p", null, "inventory", pos, rot, ut);
                }
            }
            Assert.InRange(events.Count, 10, 30);
            List<HeldPartSample> samples = HeldPartTrack.ReadSamples(events, out _, out _);
            float worst = 0f;
            foreach (var kv in truth)
            {
                HeldPartAtUT at = HeldPartTrack.Evaluate(samples, kv.Key);
                Assert.True(at.held);
                worst = Math.Max(worst, HeldPartTrack.AngleDegrees(at.rot, kv.Value));
            }
            Assert.True(worst <= HeldPartTrack.RotationThresholdDegrees + 0.5f, "worst=" + worst);
        }

        // ------------------------------------------------------------------ split seed

        [Fact]
        public void SeedSecondPieceAtSplit_RestatesAnOpenHold_NotAClosedOne()
        {
            var first = new List<SegmentEvent> { Pose(10, "p", Vector3.one, Quaternion.identity) };
            var second = new List<SegmentEvent>
            {
                new SegmentEvent { ut = 21, type = SegmentEventType.TimeJump },
                Pose(25, "p", Vector3.zero, Quaternion.identity),
            };
            Assert.True(HeldPartTrack.SeedSecondPieceAtSplit(first, second, 20));
            Assert.Equal(3, second.Count);
            Assert.Equal(20.0, second[0].ut);
            Assert.Equal(SegmentEventType.HeldPartPose, second[0].type);
            Assert.Equal(first[0].details, second[0].details);
            Assert.True(HeldPartTrack.Evaluate(HeldPartTrack.ReadSamples(second, out _, out _), 20).held);

            // Closed before the cut: nothing to re-state.
            var closed = new List<SegmentEvent>
            {
                Pose(10, "p", Vector3.one, Quaternion.identity),
                HeldPartTrack.BuildReleaseEvent(12, "p"),
            };
            var after = new List<SegmentEvent>();
            Assert.False(HeldPartTrack.SeedSecondPieceAtSplit(closed, after, 20));
            Assert.Empty(after);

            // The second piece already states the hold at the cut: no duplicate.
            var atCut = new List<SegmentEvent> { Pose(20, "p", Vector3.zero, Quaternion.identity) };
            Assert.False(HeldPartTrack.SeedSecondPieceAtSplit(
                new List<SegmentEvent> { Pose(10, "p", Vector3.one, Quaternion.identity) }, atCut, 20));
            Assert.Single(atCut);
        }

        // ------------------------------------------------------------------ classifiers / codecs

        [Fact]
        public void HeldPartEvents_AreNotGhostingTriggers()
        {
            Assert.False(GhostingTriggerClassifier.IsGhostingSegmentEvent(SegmentEventType.HeldPartPose));
            Assert.False(GhostingTriggerClassifier.IsGhostingSegmentEvent(SegmentEventType.HeldPartReleased));
            Assert.True(HeldPartTrack.IsHeldPartEvent(SegmentEventType.HeldPartPose));
            Assert.True(HeldPartTrack.IsHeldPartEvent(SegmentEventType.HeldPartReleased));
            Assert.False(HeldPartTrack.IsHeldPartEvent(SegmentEventType.FlagPickedUp));
        }

        [Fact]
        public void HeldPartEvents_SurviveTheBinarySidecarRoundTrip()
        {
            var rec = new Recording { RecordingId = "heldpartrt" };
            rec.Points.Add(new TrajectoryPoint { ut = 10, bodyName = "Kerbin", rotation = Quaternion.identity });
            rec.Points.Add(new TrajectoryPoint { ut = 20, bodyName = "Kerbin", rotation = Quaternion.identity });
            rec.SegmentEvents.Add(Pose(12, "DeployedSeismicSensor", new Vector3(0f, -0.4f, 1.2f), Yaw(30f)));
            rec.SegmentEvents.Add(HeldPartTrack.BuildReleaseEvent(14, "DeployedSeismicSensor"));

            string dir = Path.Combine(Path.GetTempPath(), "parsek-heldpart-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string path = Path.Combine(dir, rec.RecordingId + ".prec");
                TrajectorySidecarBinary.Write(path, rec, sidecarEpoch: 1);
                Assert.True(TrajectorySidecarBinary.TryProbe(path, out TrajectorySidecarProbe probe));
                var loaded = new Recording { RecordingId = rec.RecordingId };
                TrajectorySidecarBinary.Read(path, loaded, probe);
                Assert.Equal(2, loaded.SegmentEvents.Count);
                Assert.Equal(SegmentEventType.HeldPartPose, loaded.SegmentEvents[0].type);
                Assert.Equal(rec.SegmentEvents[0].details, loaded.SegmentEvents[0].details);
                Assert.Equal(SegmentEventType.HeldPartReleased, loaded.SegmentEvents[1].type);
                Assert.True(HeldPartTrack.Evaluate(HeldPartTrack.ReadSamples(loaded.SegmentEvents, out _, out _), 13).held);
            }
            finally
            {
                try { Directory.Delete(dir, true); } catch { }
            }
        }

        [Fact]
        public void RecorderClosesAnOpenHold_AtTheStopAndBeforeHandingTheVesselToTheBackground()
        {
            // The background recorder samples no held part, so an open hold left at a vessel
            // switch or a far watch handover would show the part to the end of the recording.
            string dir = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                "..", "..", "..", "..", "..", "Source", "Parsek", "Recording"));
            string recorder = SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(Path.Combine(dir, "FlightRecorder.cs"))).Replace("\r\n", "\n");
            int transition = recorder.IndexOf("public void TransitionToBackground(", StringComparison.Ordinal);
            Assert.True(transition >= 0);
            int close = recorder.IndexOf("CloseHeldPartAtStop(\"to-background\");", transition, StringComparison.Ordinal);
            int firstLookup = recorder.IndexOf("FindVesselByPid(RecordingVesselId)", transition, StringComparison.Ordinal);
            Assert.True(close > transition && close < firstLookup,
                "TransitionToBackground must close an open hold before anything else can return");

            string stop = SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(Path.Combine(dir, "FlightRecorder.StopAndFinalize.cs")));
            Assert.Contains("CloseHeldPartAtStop();", stop);
        }
    }
}
