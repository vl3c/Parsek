using System;
using System.Collections.Generic;
using System.Runtime.Serialization;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// A recording that ends in orbit while a later recording of the same vessel owns its
    /// continuation (GhostCommNet's continuation hold, takeover=later-recording-of-vessel)
    /// keeps its ghost coasting on its end orbit until that recording starts; a watch stays on
    /// it and is handed to the later recording. With no owning later recording the end is
    /// today's: a 3 s watch hold, or the ghost destroyed at its end.
    /// </summary>
    [Collection("Sequential")]
    public class ContinuationCoastTests : IDisposable
    {
        private const string Guid = "aaaaaaaa-0000-0000-0000-00000000000a";
        private readonly List<string> logLines = new List<string>();

        public ContinuationCoastTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            RecordingStore.ResetForTesting();
            GhostPlaybackLogic.ResetForTesting();
            RewindContext.ResetForTesting();
            ParsekScenario.SetInstanceForTesting(null);
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            RecordingStore.ResetForTesting();
            GhostPlaybackLogic.ResetForTesting();
            RewindContext.ResetForTesting();
            ParsekScenario.SetInstanceForTesting(null);
        }

        // ---- pure: the coast orbit ----

        [Fact]
        public void ChooseSegment_OrbitEndpoint_KeepsTheLastOrbitSegment()
        {
            Recording rec = Ended("a", 100, 200);
            rec.OrbitSegments.Add(Segment(50, 120, "Kerbin"));
            rec.OrbitSegments.Add(Segment(120, 200, "Mun"));

            Assert.True(ParsekPlaybackPolicy.TryChooseContinuationCoastSegment(
                rec, endsOnOrbitSegment: true, out OrbitSegment seg, out bool encode, out string source));
            Assert.Equal("Mun", seg.bodyName);
            Assert.Equal(120.0, seg.startUT);
            Assert.False(encode);
            Assert.Equal("last-orbit-segment", source);
        }

        [Fact]
        public void ChooseSegment_PhysicsEnd_UsesTheTerminalOrbitAndEncodesTheEndAttitude()
        {
            Recording rec = Ended("a", 100, 200);
            rec.OrbitSegments.Add(Segment(50, 120, "Kerbin"));   // an earlier coast, not the end

            Assert.True(ParsekPlaybackPolicy.TryChooseContinuationCoastSegment(
                rec, endsOnOrbitSegment: false, out OrbitSegment seg, out bool encode, out string source));
            Assert.Equal("Mun", seg.bodyName);
            Assert.Equal(rec.TerminalOrbitSemiMajorAxis, seg.semiMajorAxis);
            Assert.Equal(rec.TerminalOrbitMeanAnomalyAtEpoch, seg.meanAnomalyAtEpoch);
            Assert.Equal(rec.TerminalOrbitEpoch, seg.epoch);
            Assert.Equal(200.0, seg.startUT);
            Assert.True(encode);
            Assert.Equal("terminal-orbit", source);
        }

        [Theory]
        [InlineData(TerminalState.Landed, "Mun", "terminal-not-orbiting")]
        [InlineData(TerminalState.Destroyed, "Mun", "terminal-not-orbiting")]
        [InlineData(TerminalState.Orbiting, null, "no-terminal-orbit")]
        public void ChooseSegment_NoOrbitToCoastOn_Refuses(TerminalState terminal, string body, string expected)
        {
            Recording rec = Ended("a", 100, 200);
            rec.TerminalStateValue = terminal;
            rec.TerminalOrbitBody = body;

            Assert.False(ParsekPlaybackPolicy.TryChooseContinuationCoastSegment(
                rec, endsOnOrbitSegment: false, out _, out _, out string source));
            Assert.Equal(expected, source);
        }

        // ---- pure: one frame of a coast ----

        [Theory]
        // currentUT, takeoverDrawn, intact, waited, expected
        [InlineData(150.0, false, true, float.NaN, "Hold")]
        [InlineData(150.0, false, false, float.NaN, "ReleaseGhostLost")]
        [InlineData(90.0, false, true, float.NaN, "ReleaseInsideRecording")]
        [InlineData(100.0, true, true, float.NaN, "ReleaseInsideRecording")]
        [InlineData(210.0, true, true, 0f, "HandOver")]
        [InlineData(210.0, false, true, 1f, "Hold")]
        [InlineData(210.0, false, true, 30f, "ReleaseTakeoverMissed")]
        [InlineData(400.0, false, true, 0f, "ReleaseTakeoverMissed")]
        public void DecideStep_TruthTable(double currentUT, bool takeoverDrawn, bool intact, float waited,
            string expectedName)
        {
            var expected = (ContinuationCoastStep)Enum.Parse(typeof(ContinuationCoastStep), expectedName);
            // Recording ends at 100, the later one runs 200 to 300.
            Assert.Equal(expected, ParsekPlaybackPolicy.DecideContinuationCoastStep(
                currentUT, 100.0, 200.0, 300.0, intact, takeoverDrawn, waited, 30f));
        }

        // ---- the policy, driven through the engine's real completion tail ----

        [Fact]
        public void WatchedEnd_LaterRecordingOwnsIt_CoastsThenHandsTheWatchOver()
        {
            Recording first = Ended("first", 100, 200);
            Recording later = Ended("later", 1082, 1102);
            first.TerminalSpawnSupersededByRecordingId = later.RecordingId;
            RecordingStore.AddRecordingWithTreeForTesting(first);
            RecordingStore.AddRecordingWithTreeForTesting(later);
            int fi = IndexOf(first), li = IndexOf(later);

            double ut = 201.0;
            float now = 10f;
            bool laterDrawn = false;
            var calls = new List<string>();
            var engine = MakeEngine();
            var policy = MakePolicy(engine, () => ut, () => now, () => fi, calls, () => laterDrawn);
            engine.ghostStates[fi] = new GhostPlaybackState { vesselName = first.VesselName };

            engine.RunPastEndFrameTailForTesting(fi, first, Flags(first), ut, queueCompletion: true);

            Assert.True(engine.HasGhost(fi));
            Assert.True(policy.continuationCoasts.ContainsKey(first.RecordingId));
            Assert.DoesNotContain(calls, c => c.StartsWith("hold:", StringComparison.Ordinal));
            Assert.Contains(logLines, l => l.Contains("[Policy]")
                && l.Contains("Watch hold extended: the watched ghost coasts past its end for the later recording")
                && l.Contains("endUT=200.0") && l.Contains("until=1082.0") && l.Contains("id=later")
                && l.Contains("orbit=terminal-orbit"));

            // The gap: the ghost is drawn on its orbit every frame, the watch untouched.
            for (int k = 0; k < 3; k++)
            {
                ut = 300.0 + k * 200.0;
                now += 1f;
                policy.UpdateContinuationCoasts();
            }
            Assert.Equal(3, calls.FindAll(c => c == "position:first").Count);
            Assert.True(engine.HasGhost(fi));

            // The engine keeps holding the coasting ghost.
            Assert.True(engine.IsGhostHeld(fi));

            // The later recording starts and its ghost is drawn: watch handed over, coast gone.
            ut = 1082.5;
            laterDrawn = true;
            policy.UpdateContinuationCoasts();
            Assert.Contains("transfer:" + li, calls);
            Assert.False(engine.HasGhost(fi));
            Assert.Empty(policy.continuationCoasts);
            Assert.Contains(logLines, l => l.Contains("Continuation coast HandOver")
                && l.Contains("watch handed to the later recording"));
        }

        [Fact]
        public void UnwatchedEnd_LaterRecordingOwnsIt_GhostCoastsUntilTheTakeover()
        {
            Recording first = Ended("first", 100, 200);
            Recording later = Ended("later", 1082, 1102);
            first.TerminalSpawnSupersededByRecordingId = later.RecordingId;
            RecordingStore.AddRecordingWithTreeForTesting(first);
            RecordingStore.AddRecordingWithTreeForTesting(later);
            int fi = IndexOf(first);

            double ut = 201.0;
            bool laterDrawn = false;
            var calls = new List<string>();
            var engine = MakeEngine();
            var policy = MakePolicy(engine, () => ut, () => 5f, () => -1, calls, () => laterDrawn);
            engine.ghostStates[fi] = new GhostPlaybackState { vesselName = first.VesselName };

            engine.RunPastEndFrameTailForTesting(fi, first, Flags(first), ut, queueCompletion: true);
            Assert.True(engine.HasGhost(fi));
            Assert.Contains(logLines, l => l.Contains("Ghost coasts past its end for the later recording"));

            ut = 1083.0;
            laterDrawn = true;
            policy.UpdateContinuationCoasts();
            Assert.False(engine.HasGhost(fi));
            Assert.DoesNotContain(calls, c => c.StartsWith("transfer:", StringComparison.Ordinal));
        }

        [Fact]
        public void WatchedCoast_TakeoverNeverDrawn_FallsBackToTheEndHold()
        {
            Recording first = Ended("first", 100, 200);
            Recording later = Ended("later", 1082, 1102);
            first.TerminalSpawnSupersededByRecordingId = later.RecordingId;
            RecordingStore.AddRecordingWithTreeForTesting(first);
            RecordingStore.AddRecordingWithTreeForTesting(later);
            int fi = IndexOf(first);

            double ut = 201.0;
            float now = 10f;
            var calls = new List<string>();
            var engine = MakeEngine();
            var policy = MakePolicy(engine, () => ut, () => now, () => fi, calls, () => false);
            engine.ghostStates[fi] = new GhostPlaybackState { vesselName = first.VesselName };
            engine.RunPastEndFrameTailForTesting(fi, first, Flags(first), ut, queueCompletion: true);

            ut = 1083.0;
            policy.UpdateContinuationCoasts();   // reaches the takeover UT, starts the wait
            now += ParsekPlaybackPolicy.ContinuationCoastTakeoverWaitSeconds + 1f;
            policy.UpdateContinuationCoasts();

            Assert.Contains("hold:" + (now + ParsekPlaybackPolicy.ContinuationCoastFallbackHoldSeconds)
                .ToString("F1", System.Globalization.CultureInfo.InvariantCulture), calls);
            Assert.Empty(policy.continuationCoasts);
            Assert.True(engine.HasGhost(fi));   // the end hold destroys it when it expires
            Assert.Contains(logLines, l => l.Contains("Continuation coast ReleaseTakeoverMissed")
                && l.Contains("fallback to the end hold"));
        }

        [Fact]
        public void WatchedEnd_NoLaterRecording_KeepsTheThreeSecondHold()
        {
            Recording only = Ended("only", 100, 200);
            RecordingStore.AddRecordingWithTreeForTesting(only);
            int oi = IndexOf(only);

            var calls = new List<string>();
            var engine = MakeEngine();
            var policy = MakePolicy(engine, () => 201.0, () => 10f, () => oi, calls, () => false);
            engine.ghostStates[oi] = new GhostPlaybackState { vesselName = only.VesselName };

            // The plain end hold reads the live warp rate and the host's watch controller,
            // which a headless test does not have: the throw shows the old path ran after the
            // coast was declined.
            Assert.ThrowsAny<Exception>(() =>
                engine.RunPastEndFrameTailForTesting(oi, only, Flags(only), 201.0, queueCompletion: true));
            Assert.Empty(policy.continuationCoasts);
            Assert.Contains(logLines, l => l.Contains("No continuation coast for #" + oi)
                && l.Contains("watched=True") && l.Contains("end behaviour unchanged"));
        }

        [Fact]
        public void UnwatchedEnd_NoLaterRecording_GhostDestroyedAtItsEnd()
        {
            Recording only = Ended("only", 100, 200);
            RecordingStore.AddRecordingWithTreeForTesting(only);
            int oi = IndexOf(only);

            var engine = MakeEngine();
            var policy = MakePolicy(engine, () => 201.0, () => 10f, () => -1, new List<string>(), () => false);
            engine.ghostStates[oi] = new GhostPlaybackState { vesselName = only.VesselName };

            engine.RunPastEndFrameTailForTesting(oi, only, Flags(only), 201.0, queueCompletion: true);

            Assert.False(engine.HasGhost(oi));
            Assert.Empty(policy.continuationCoasts);
        }

        [Fact]
        public void DestroyedCoastingGhost_DropsItsCoast()
        {
            Recording first = Ended("first", 100, 200);
            Recording later = Ended("later", 1082, 1102);
            first.TerminalSpawnSupersededByRecordingId = later.RecordingId;
            RecordingStore.AddRecordingWithTreeForTesting(first);
            RecordingStore.AddRecordingWithTreeForTesting(later);
            int fi = IndexOf(first);

            var engine = MakeEngine();
            var policy = MakePolicy(engine, () => 201.0, () => 10f, () => -1, new List<string>(), () => false);
            engine.ghostStates[fi] = new GhostPlaybackState { vesselName = first.VesselName };
            engine.RunPastEndFrameTailForTesting(fi, first, Flags(first), 201.0, queueCompletion: true);
            Assert.NotEmpty(policy.continuationCoasts);

            engine.DestroyGhost(fi, first, default(TrajectoryPlaybackFlags), reason: "soft cap");

            Assert.Empty(policy.continuationCoasts);
            Assert.Contains(logLines, l => l.Contains("Continuation coast dropped: ghost destroyed id=first"));
        }

        [Fact]
        public void TakeoverCandidate_OnlyADrawnRecordingInEffect()
        {
            Recording rec = Ended("x", 100, 200);
            var none = new Dictionary<string, TimelineInactiveReason>();
            Assert.True(ParsekPlaybackPolicy.IsCoastTakeoverCandidate(rec, none));
            Assert.True(ParsekPlaybackPolicy.IsCoastTakeoverCandidate(rec, null));
            Assert.False(ParsekPlaybackPolicy.IsCoastTakeoverCandidate(null, none));
            Assert.False(ParsekPlaybackPolicy.IsCoastTakeoverCandidate(rec,
                new Dictionary<string, TimelineInactiveReason> { { "x", TimelineInactiveReason.RewindRetired } }));
            Assert.False(ParsekPlaybackPolicy.IsCoastTakeoverCandidate(rec,
                new Dictionary<string, TimelineInactiveReason> { { "x", TimelineInactiveReason.SupersededByRelation } }));
            rec.PlaybackEnabled = false;
            Assert.False(ParsekPlaybackPolicy.IsCoastTakeoverCandidate(rec, none));
        }

        [Fact]
        public void UnwatchedEnd_TakeoverToggledOff_NoCoast()
        {
            Recording first = Ended("first", 100, 200);
            Recording later = Ended("later", 1082, 1102);
            later.PlaybackEnabled = false;
            first.TerminalSpawnSupersededByRecordingId = later.RecordingId;
            RecordingStore.AddRecordingWithTreeForTesting(first);
            RecordingStore.AddRecordingWithTreeForTesting(later);
            int fi = IndexOf(first);

            var engine = MakeEngine();
            var policy = MakePolicy(engine, () => 201.0, () => 10f, () => -1, new List<string>(), () => false);
            engine.ghostStates[fi] = new GhostPlaybackState { vesselName = first.VesselName };
            engine.RunPastEndFrameTailForTesting(fi, first, Flags(first), 201.0, queueCompletion: true);

            Assert.Empty(policy.continuationCoasts);
            Assert.False(engine.HasGhost(fi));
            Assert.Contains(logLines, l => l.Contains("No continuation coast for")
                && l.Contains("id=first") && l.Contains("1 hidden or inactive left out"));
        }

        [Fact]
        public void UnwatchedEnd_TakeoverRetiredByARewind_NoCoast()
        {
            Recording first = Ended("first", 100, 200);
            Recording later = Ended("later", 1082, 1102);
            first.TerminalSpawnSupersededByRecordingId = later.RecordingId;
            RecordingStore.AddRecordingWithTreeForTesting(first);
            RecordingStore.AddRecordingWithTreeForTesting(later);
            int fi = IndexOf(first);

            var engine = MakeEngine();
            var policy = MakePolicy(engine, () => 201.0, () => 10f, () => -1, new List<string>(), () => false,
                new Dictionary<string, TimelineInactiveReason> { { "later", TimelineInactiveReason.RewindRetired } });
            engine.ghostStates[fi] = new GhostPlaybackState { vesselName = first.VesselName };
            engine.RunPastEndFrameTailForTesting(fi, first, Flags(first), 201.0, queueCompletion: true);

            Assert.Empty(policy.continuationCoasts);
            Assert.False(engine.HasGhost(fi));
            Assert.Contains(logLines, l => l.Contains("No continuation coast for") && l.Contains("id=first"));
        }

        [Fact]
        public void HiddenEarlierCarrier_TheCoastWaitsForTheDrawnLaterRecording()
        {
            Recording first = Ended("first", 100, 200);
            Recording hidden = Ended("hidden", 500, 520);
            hidden.PlaybackEnabled = false;
            Recording later = Ended("later", 1082, 1102);
            first.TerminalSpawnSupersededByRecordingId = later.RecordingId;
            RecordingStore.AddRecordingWithTreeForTesting(first);
            RecordingStore.AddRecordingWithTreeForTesting(hidden);
            RecordingStore.AddRecordingWithTreeForTesting(later);
            int fi = IndexOf(first);

            var engine = MakeEngine();
            var policy = MakePolicy(engine, () => 201.0, () => 10f, () => -1, new List<string>(), () => false);
            engine.ghostStates[fi] = new GhostPlaybackState { vesselName = first.VesselName };
            engine.RunPastEndFrameTailForTesting(fi, first, Flags(first), 201.0, queueCompletion: true);

            Assert.True(policy.continuationCoasts.TryGetValue("first", out ContinuationCoast coast));
            Assert.Equal("later", coast.TakeoverRecordingId);
            Assert.Equal(1082.0, coast.TakeoverUT);
            Assert.Contains(logLines, l => l.Contains("Ghost coasts past its end for the later recording")
                && l.Contains("until=1082.0") && l.Contains("id=later"));
        }

        // ---- fixtures ----

        private static Recording Ended(string id, double start, double end)
        {
            return new Recording
            {
                RecordingId = id,
                VesselName = "P1",
                VesselPersistentId = 4242,
                RecordedVesselGuid = Guid,
                ExplicitStartUT = start,
                ExplicitEndUT = end,
                TerminalStateValue = TerminalState.Orbiting,
                TerminalOrbitBody = "Mun",
                TerminalOrbitInclination = 3.0,
                TerminalOrbitEccentricity = 0.01,
                TerminalOrbitSemiMajorAxis = 250000.0,
                TerminalOrbitLAN = 10.0,
                TerminalOrbitArgumentOfPeriapsis = 20.0,
                TerminalOrbitMeanAnomalyAtEpoch = 0.5,
                TerminalOrbitEpoch = end,
            };
        }

        private static OrbitSegment Segment(double start, double end, string body)
        {
            return new OrbitSegment
            {
                startUT = start,
                endUT = end,
                bodyName = body,
                semiMajorAxis = 700000.0,
                eccentricity = 0.01,
                epoch = start,
            };
        }

        private static TrajectoryPlaybackFlags Flags(Recording rec)
        {
            return new TrajectoryPlaybackFlags
            {
                recordingId = rec.RecordingId,
                needsSpawn = false,
                chainEndUT = rec.EndUT,
            };
        }

        private static GhostPlaybackEngine MakeEngine()
        {
            return new GhostPlaybackEngine(null) { DestroyGhostResourcesOverrideForTesting = s => { } };
        }

        private static ParsekPlaybackPolicy MakePolicy(GhostPlaybackEngine engine, Func<double> ut,
            Func<float> now, Func<int> watched, List<string> calls, Func<bool> laterDrawn,
            Dictionary<string, TimelineInactiveReason> inactive = null)
        {
            var host = (ParsekFlight)FormatterServices.GetUninitializedObject(typeof(ParsekFlight));
            var inactiveIds = inactive ?? new Dictionary<string, TimelineInactiveReason>();
            return new ParsekPlaybackPolicy(engine, host)
            {
                TimelineInactiveIdsOverrideForTesting = c => inactiveIds,
                IsWarpActiveOverrideForTesting = () => false,
                CurrentUTOverrideForTesting = ut,
                CurrentRealTimeOverrideForTesting = now,
                WatchedRecordingIndexOverrideForTesting = watched,
                ExitWatchModeOverrideForTesting = () => calls.Add("exit-watch"),
                SpawnVesselOrChainTipOverrideForTesting = (r, i) => calls.Add("spawn"),
                PositionContinuationCoastOverrideForTesting = (coast, t) =>
                {
                    calls.Add("position:" + coast.RecordingId);
                    return true;
                },
                TransferWatchOverrideForTesting = idx =>
                {
                    calls.Add("transfer:" + idx);
                    return true;
                },
                StartWatchHoldOverrideForTesting = until => calls.Add(
                    "hold:" + until.ToString("F1", System.Globalization.CultureInfo.InvariantCulture)),
                IsGhostDrawnOverrideForTesting = idx => laterDrawn(),
                FindNextWatchTargetOverrideForTesting = (idx, rec) => -1,
            };
        }

        private static int IndexOf(Recording rec)
        {
            var committed = RecordingStore.CommittedRecordings;
            for (int k = 0; k < committed.Count; k++)
                if (ReferenceEquals(committed[k], rec)) return k;
            return -1;
        }
    }
}
