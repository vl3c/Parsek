using System;
using System.Collections.Generic;
using System.Runtime.Serialization;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// A recording that ends in orbit and whose later recording of the same vessel is linked
    /// into its tree as a vessel-switch continuation child (a Tracking Station Fly onto the
    /// vessel, relinked at load) owns the continuation exactly like an unlinked later
    /// recording: the watch coasts the ghost on its end orbit through the gap and hands over
    /// once at the child's start, and CommNet's gap hold reads the same takeover (todo
    /// WATCH-COAST-SWITCH-CHILD). A child already running at the end, a child of another
    /// launch, and a retired child never coast.
    /// </summary>
    [Collection("Sequential")]
    public class ContinuationCoastSwitchChildTests : IDisposable
    {
        private const string Guid = "bbbbbbbb-0000-0000-0000-00000000000b";
        private const string OtherGuid = "cccccccc-0000-0000-0000-00000000000c";
        private readonly List<string> logLines = new List<string>();

        public ContinuationCoastSwitchChildTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            RecordingStore.ResetForTesting();
            GhostPlaybackLogic.ResetForTesting();
            GhostPlaybackLogic.SetVesselExistsOverrideForTesting(pid => false);
            RewindContext.ResetForTesting();
            ParsekScenario.SetInstanceForTesting(null);
            EffectiveState.ResetCachesForTesting();
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose()
        {
            GhostPlaybackLogic.ResetVesselExistsOverride();
            ParsekLog.ResetTestOverrides();
            RecordingStore.ResetForTesting();
            GhostPlaybackLogic.ResetForTesting();
            RewindContext.ResetForTesting();
            ParsekScenario.SetInstanceForTesting(null);
            EffectiveState.ResetCachesForTesting();
        }

        // ---- pure: the ownership leaf ----

        [Fact]
        public void OwnershipLeaf_NoChildBranchPoint_IsLeaf()
        {
            Recording rec = Ended("a", 100, 200, Guid);
            Assert.True(GhostPlaybackLogic.IsContinuationOwnershipLeaf(rec));
            Assert.False(GhostPlaybackLogic.IsContinuationOwnershipLeaf(null));
        }

        [Fact]
        public void OwnershipLeaf_SwitchChildOfTheSameLaunch_IsLeaf()
        {
            Recording first, later;
            BuildSwitchTree(out first, out later, 1082, 1102, Guid, BranchPointType.VesselSwitchContinuation);
            Assert.False(GhostPlaybackLogic.IsEffectiveLeafForVessel(first));   // the spawn gate's answer stays
            Assert.True(GhostPlaybackLogic.IsContinuationOwnershipLeaf(first));
            Assert.Contains(logLines, l => l.Contains("[Spawner]")
                && l.Contains("IsContinuationOwnershipLeaf: recording first")
                && l.Contains("switch-continuation branch point bp-switch child=later sameLaunchChildren=1"));
        }

        [Fact]
        public void OwnershipLeaf_SwitchChildOfAnotherLaunch_IsNotLeaf()
        {
            Recording first, later;
            BuildSwitchTree(out first, out later, 1082, 1102, OtherGuid, BranchPointType.VesselSwitchContinuation);
            Assert.False(GhostPlaybackLogic.IsContinuationOwnershipLeaf(first));
        }

        [Theory]
        [InlineData(BranchPointType.Breakup)]
        [InlineData(BranchPointType.JointBreak)]
        [InlineData(BranchPointType.Undock)]
        public void OwnershipLeaf_SamePidChildOfASplit_IsNotLeaf(BranchPointType type)
        {
            Recording first, later;
            BuildSwitchTree(out first, out later, 1082, 1102, Guid, type);
            Assert.False(GhostPlaybackLogic.IsContinuationOwnershipLeaf(first));
        }

        // ---- the policy, driven through the engine's real completion tail ----

        // marked: the end spawn names the later flight. Without the mark the switch link alone says it
        // (a ship flown on before Parsek ever took a real vessel for the one it left).
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void WatchedEnd_SwitchChildAfterAGap_CoastsAndHandsOverOnce(bool marked)
        {
            Recording first, later;
            BuildSwitchTree(out first, out later, 1082, 1102, Guid, BranchPointType.VesselSwitchContinuation);
            first.TerminalSpawnSupersededByRecordingId = marked ? later.RecordingId : null;
            int fi = IndexOf(first), li = IndexOf(later);

            double ut = 201.0;
            float now = 10f;
            bool laterDrawn = false;
            var calls = new List<string>();
            var engine = MakeEngine();
            var policy = MakePolicy(engine, () => ut, () => now, () => fi, calls, () => laterDrawn);
            engine.ghostStates[fi] = new GhostPlaybackState { vesselName = first.VesselName };

            engine.RunPastEndFrameTailForTesting(fi, first, Flags(first), ut, queueCompletion: true);

            Assert.True(policy.continuationCoasts.ContainsKey(first.RecordingId));
            Assert.DoesNotContain(logLines, l => l.Contains("Watch hold started for #" + fi));
            Assert.DoesNotContain(calls, c => c.StartsWith("endhold:", StringComparison.Ordinal));
            Assert.Contains(logLines, l => l.Contains("Watch hold extended: the watched ghost coasts")
                && l.Contains("until=1082.0") && l.Contains("id=later"));

            for (int k = 0; k < 3; k++)
            {
                ut = 300.0 + k * 200.0;
                now += 1f;
                policy.UpdateContinuationCoasts();
            }
            Assert.DoesNotContain(calls, c => c.StartsWith("transfer:", StringComparison.Ordinal));

            ut = 1082.5;
            laterDrawn = true;
            policy.UpdateContinuationCoasts();
            policy.UpdateContinuationCoasts();
            Assert.Single(calls.FindAll(c => c.StartsWith("transfer:", StringComparison.Ordinal)));
            Assert.Contains("transfer:" + li, calls);
            Assert.False(engine.HasGhost(fi));
            Assert.Empty(policy.continuationCoasts);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void WatchedEnd_SwitchChildWithoutAGap_NoCoast_PlainTransfer(bool marked)
        {
            Recording first, later;
            BuildSwitchTree(out first, out later, 200, 300, Guid, BranchPointType.VesselSwitchContinuation);
            first.TerminalSpawnSupersededByRecordingId = marked ? later.RecordingId : null;
            int fi = IndexOf(first), li = IndexOf(later);

            // The watch's own target search over the real tree finds the drawn child at the
            // end, so the completion hands the watch straight to it (no coast, no hold).
            Assert.Equal(li, GhostPlaybackLogic.FindNextWatchTarget(first, RecordingStore.CommittedRecordings,
                RecordingStore.CommittedTrees, i => i == li));

            var engine = MakeEngine();
            var policy = MakePolicy(engine, () => 201.0, () => 10f, () => -1, new List<string>(), () => true);

            // Unwatched, the coast itself refuses: the child carries the vessel at the end.
            var state = new GhostPlaybackState { vesselName = first.VesselName };
            engine.ghostStates[fi] = state;
            var evt = new PlaybackCompletedEvent
            {
                Index = fi, Trajectory = first, State = state, Flags = Flags(first), CurrentUT = 201.0,
                GhostWasActive = true,
            };
            Assert.False(policy.TryStartContinuationCoast(evt, watched: false));
            Assert.Contains(logLines, l => l.Contains("No continuation coast for")
                && l.Contains("a later recording already carries the vessel at its end"));
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void WatchedEnd_SwitchChildOfAnotherLaunch_NoCoast(bool marked)
        {
            Recording first, later;
            BuildSwitchTree(out first, out later, 1082, 1102, OtherGuid, BranchPointType.VesselSwitchContinuation);
            first.TerminalSpawnSupersededByRecordingId = marked ? later.RecordingId : null;
            int fi = IndexOf(first);

            var calls = new List<string>();
            var engine = MakeEngine();
            var policy = MakePolicy(engine, () => 201.0, () => 10f, () => fi, calls, () => false);
            engine.ghostStates[fi] = new GhostPlaybackState { vesselName = first.VesselName };

            engine.RunPastEndFrameTailForTesting(fi, first, Flags(first), 201.0, queueCompletion: true);

            Assert.Empty(policy.continuationCoasts);
            Assert.Contains(logLines, l => l.Contains("No continuation coast for")
                && l.Contains("terminal spawn not owned by a later recording"));
            Assert.Contains(calls, c => c.StartsWith("endhold:", StringComparison.Ordinal));
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void UnwatchedEnd_SwitchChildRetiredByARewind_NoCoast(bool marked)
        {
            Recording first, later;
            BuildSwitchTree(out first, out later, 1082, 1102, Guid, BranchPointType.VesselSwitchContinuation);
            first.TerminalSpawnSupersededByRecordingId = marked ? later.RecordingId : null;
            int fi = IndexOf(first);

            var scenario = new ParsekScenario();
            scenario.RecordingRewindRetirements.Add(new RecordingRewindRetirement { RecordingId = "later" });
            ParsekScenario.SetInstanceForTesting(scenario);
            var engine = MakeEngine();
            var policy = MakePolicy(engine, () => 201.0, () => 10f, () => -1, new List<string>(), () => false);
            engine.ghostStates[fi] = new GhostPlaybackState { vesselName = first.VesselName };

            engine.RunPastEndFrameTailForTesting(fi, first, Flags(first), 201.0, queueCompletion: true);

            Assert.Empty(policy.continuationCoasts);
            Assert.False(engine.HasGhost(fi));
            Assert.Contains(logLines, l => l.Contains("No continuation coast for") && l.Contains("id=first")
                && l.Contains("left out"));
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void UnwatchedEnd_SwitchChildSupersededByARelation_NoCoast(bool marked)
        {
            Recording first, later;
            BuildSwitchTree(out first, out later, 1082, 1102, Guid, BranchPointType.VesselSwitchContinuation);
            first.TerminalSpawnSupersededByRecordingId = marked ? later.RecordingId : null;
            int fi = IndexOf(first);

            var scenario = new ParsekScenario();
            scenario.RecordingSupersedes.Add(new RecordingSupersedeRelation
            {
                RelationId = "rel-1", OldRecordingId = "later", NewRecordingId = "elsewhere",
            });
            ParsekScenario.SetInstanceForTesting(scenario);
            EffectiveState.ResetCachesForTesting();
            var engine = MakeEngine();
            var policy = MakePolicy(engine, () => 201.0, () => 10f, () => -1, new List<string>(), () => false);
            engine.ghostStates[fi] = new GhostPlaybackState { vesselName = first.VesselName };

            engine.RunPastEndFrameTailForTesting(fi, first, Flags(first), 201.0, queueCompletion: true);

            Assert.Empty(policy.continuationCoasts);
            Assert.False(engine.HasGhost(fi));
        }

        // ---- CommNet's gap hold reads the same takeover ----

        // putBack: the child flies the ship Parsek put back, which has a PID and a guid of its own.
        [Theory]
        [InlineData(true, false)]
        [InlineData(false, false)]
        [InlineData(false, true)]
        public void CommNetHold_SwitchChildAfterAGap_HoldsUntilTheChildStarts(bool marked, bool putBack)
        {
            Recording first, later;
            BuildSwitchTree(out first, out later, 1082, 1102, putBack ? OtherGuid : Guid,
                BranchPointType.VesselSwitchContinuation);
            first.TerminalSpawnSupersededByRecordingId = marked ? later.RecordingId : null;
            if (putBack)
            {
                later.VesselPersistentId = 777;
                later.SwitchSegmentSessionId = "switch-1";
            }

            var input = new GhostCommNetEligibilityInput
            {
                HasRecordingId = true, HasRenderableData = true,
                ActivationStartUT = 100, EndUT = 200, ChainEndUT = 200,
            };
            GhostCommNetMath.ApplyContinuationHold(ref input, first, RecordingStore.CommittedRecordings, null,
                false, r => false, "FLIGHT", null, null);
            Assert.True(input.HasContinuationHold);
            Assert.Equal(1082.0, input.ContinuationHoldUntilUT, 6);

            ContinuationTakeover takeover = GhostCommNetMath.ResolveContinuationTakeover(
                first, RecordingStore.CommittedRecordings, null, null, out Recording carrier);
            Assert.Equal(ContinuationTakeoverKind.HoldUntil, takeover.Kind);
            Assert.Same(later, carrier);
        }

        // ---- the flight map keeps an orbiting one the same way ----

        [Fact]
        public void MapVessel_UnmarkedSwitchParent_WaitsForTheChildAndForNoSpawn()
        {
            Recording first, later;
            BuildSwitchTree(out first, out later, 1082, 1102, Guid, BranchPointType.VesselSwitchContinuation);
            first.VesselSnapshot = new ConfigNode("VESSEL");
            var rows = RecordingStore.CommittedRecordings;

            Assert.False(ParsekPlaybackPolicy.ShouldRetainMapPresenceForTerminalRealSpawn(first, false));
            Assert.True(ParsekPlaybackPolicy.ShouldRetainMapPresenceForContinuationHold(
                first, false, false, 600, rows, out double until, out string carrier));
            Assert.Equal(1082.0, until, 6);
            Assert.Equal("later", carrier);
            Assert.False(ParsekPlaybackPolicy.ShouldRetainMapPresenceForContinuationHold(
                first, false, false, 1082, rows, out _, out _));

            // Mirror: with no later flight the map waits for the real vessel.
            first.ChildBranchPointId = null;
            Assert.True(ParsekPlaybackPolicy.ShouldRetainMapPresenceForTerminalRealSpawn(first, false));
            Assert.False(ParsekPlaybackPolicy.ShouldRetainMapPresenceForContinuationHold(
                first, false, false, 600, rows, out _, out _));
        }

        // ---- pure: the watched hold placement ----

        [Theory]
        // held, pastEnd, coasting, visuals, placedThisFrame, terminal, expected, reason
        [InlineData(false, true, false, true, false, TerminalState.Orbiting, "None", "not-held")]
        [InlineData(true, false, false, true, false, TerminalState.Orbiting, "None", "inside-recording")]
        [InlineData(true, true, true, true, false, TerminalState.Orbiting, "None", "coasting")]
        [InlineData(true, true, false, false, false, TerminalState.Orbiting, "None", "no-loaded-visuals")]
        [InlineData(true, true, false, true, true, TerminalState.Orbiting, "None", "placed-this-frame")]
        [InlineData(true, true, false, true, false, TerminalState.Orbiting, "EndOrbit", "end-orbit")]
        [InlineData(true, true, false, true, false, TerminalState.Landed, "BodyFixed", "body-fixed")]
        [InlineData(true, true, false, true, false, TerminalState.SubOrbital, "BodyFixed", "body-fixed")]
        [InlineData(true, true, false, true, false, TerminalState.Destroyed, "BodyFixed", "body-fixed")]
        public void DecideWatchedHoldPlacement_TruthTable(bool held, bool pastEnd, bool coasting, bool visuals,
            bool placed, TerminalState terminal, string expectedName, string expectedReason)
        {
            var expected = (WatchedHoldPlacement)Enum.Parse(typeof(WatchedHoldPlacement), expectedName);
            Assert.Equal(expected, ParsekPlaybackPolicy.DecideWatchedHoldPlacement(
                held, pastEnd, coasting, visuals, placed, terminal, out string reason));
            Assert.Equal(expectedReason, reason);
        }

        [Fact]
        public void DecideWatchedHoldPlacement_NoTerminal_IsBodyFixed()
        {
            Assert.Equal(WatchedHoldPlacement.BodyFixed, ParsekPlaybackPolicy.DecideWatchedHoldPlacement(
                true, true, false, true, false, null, out _));
        }

        [Fact]
        public void DecideWatchedHoldPlacement_UnfinishedOnAClearOrbit_IsEndOrbit()
        {
            Assert.Equal(WatchedHoldPlacement.EndOrbit, ParsekPlaybackPolicy.DecideWatchedHoldPlacement(
                true, true, false, true, false, null, out string reason, unfinishedOnClearOrbit: true));
            Assert.Equal("end-orbit-unfinished", reason);
            Assert.Equal(WatchedHoldPlacement.BodyFixed, ParsekPlaybackPolicy.DecideWatchedHoldPlacement(
                true, true, false, true, false, TerminalState.Landed, out _, unfinishedOnClearOrbit: true));
        }

        // ---- pure: a restore at a later Fly does not resume the old recording across the gap ----

        [Theory]
        // endUT, liveUT, expected
        [InlineData(469.87, 469.91, false)]     // the in-flight commit's own resume
        [InlineData(469.87, 479.80, false)]     // inside the tolerance
        [InlineData(469.87, 479.90, true)]
        [InlineData(469.87, 1190.2, true)]      // FW-24's Tracking Station Fly after the gap
        [InlineData(double.NaN, 1190.2, false)]
        [InlineData(469.87, double.NaN, false)]
        [InlineData(469.87, double.PositiveInfinity, false)]
        public void IsResumeAcrossRecordingGap_TruthTable(double endUT, double liveUT, bool expected)
        {
            Assert.Equal(expected, ParsekFlight.IsResumeAcrossRecordingGap(endUT, liveUT, out double gap));
            if (expected)
                Assert.Equal(liveUT - endUT, gap, 6);
        }

        [Theory]
        // priorEndUT, bufferedStartUT, expected
        [InlineData(469.87, 1190.2, true)]      // a restore resumed the parent at the switch
        [InlineData(469.87, 470.0, false)]      // the recorder sampled the parent since its end
        [InlineData(1190.0, 1190.2, false)]     // flushed into the parent, contiguous
        [InlineData(469.87, double.NaN, false)] // nothing buffered
        [InlineData(double.NaN, 1190.2, false)]
        public void ShouldDropPriorRecorderAcrossGap_TruthTable(double priorEndUT, double bufferedStartUT, bool expected)
        {
            Assert.Equal(expected,
                ParsekFlightSwitchContinuation.ShouldDropPriorRecorderAcrossGap(priorEndUT, bufferedStartUT));
        }

        // ---- fixtures ----

        private static void BuildSwitchTree(out Recording first, out Recording later,
            double laterStart, double laterEnd, string laterGuid, BranchPointType type)
        {
            first = Ended("first", 100, 200, Guid);
            later = Ended("later", laterStart, laterEnd, laterGuid);
            RecordingStore.AddRecordingWithTreeForTesting(first);
            RecordingTree tree = null;
            foreach (var t in RecordingStore.CommittedTrees)
                if (t.Id == first.TreeId) tree = t;
            first.ChildBranchPointId = "bp-switch";
            later.TreeId = first.TreeId;
            later.ParentBranchPointId = "bp-switch";
            tree.AddOrReplaceRecording(later);
            tree.BranchPoints.Add(new BranchPoint
            {
                Id = "bp-switch",
                Type = type,
                UT = laterStart,
                ParentRecordingIds = new List<string> { "first" },
                ChildRecordingIds = new List<string> { "later" },
            });
            RecordingStore.AddRecordingWithTreeForTesting(later);
        }

        internal static Recording Ended(string id, double start, double end, string guid)
        {
            return new Recording
            {
                RecordingId = id,
                VesselName = "P1",
                VesselPersistentId = 4242,
                RecordedVesselGuid = guid,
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

        private static TrajectoryPlaybackFlags Flags(Recording rec)
        {
            return new TrajectoryPlaybackFlags
            {
                recordingId = rec.RecordingId,
                needsSpawn = false,
                chainEndUT = rec.EndUT,
            };
        }

        internal static GhostPlaybackEngine MakeEngine()
        {
            return new GhostPlaybackEngine(null) { DestroyGhostResourcesOverrideForTesting = s => { } };
        }

        internal static ParsekPlaybackPolicy MakePolicy(GhostPlaybackEngine engine, Func<double> ut,
            Func<float> now, Func<int> watched, List<string> calls, Func<bool> laterDrawn,
            Func<int, Recording, int> findNext = null, Dictionary<uint, GhostChain> chains = null)
        {
            var host = (ParsekFlight)FormatterServices.GetUninitializedObject(typeof(ParsekFlight));
            host.activeGhostChains = chains;
            return new ParsekPlaybackPolicy(engine, host)
            {
                IsWarpActiveOverrideForTesting = () => false,
                WarpRateOverrideForTesting = () => 1f,
                StartEndWatchHoldOverrideForTesting = (until, pending, max) => calls.Add(
                    "endhold:" + until.ToString("F1", System.Globalization.CultureInfo.InvariantCulture)),
                ApplyContinuationCoastVisibilityOverrideForTesting = (coast, visible) => calls.Add(
                    "visible:" + coast.RecordingId + "=" + visible),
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
                FindNextWatchTargetOverrideForTesting = findNext ?? ((idx, rec) => -1),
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
