using System;
using System.Collections.Generic;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// A flight saved as several missions goes on past the end of each (todo
    /// REWATCH-STOPS-BEFORE-THE-LATER-MISSIONS, flight recorder design 14.1): no branch point links the two
    /// recordings, and often no mark. The ship waits as a ghost over a stretch nobody recorded, no real one
    /// comes there, and the watch goes on with the later mission. The same as
    /// <see cref="ContinuationCoastSwitchChildTests"/> holds of a switch back within one mission.
    /// </summary>
    [Collection("Sequential")]
    public class JoinedFlightSeamFollowTests : IDisposable
    {
        private const string Guid = "bbbbbbbb-0000-0000-0000-00000000000b";
        private readonly List<string> logLines = new List<string>();
        private Recording first, later;
        private int fi, li;

        public JoinedFlightSeamFollowTests()
        {
            Reset();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            GhostPlaybackLogic.SetVesselExistsOverrideForTesting(pid => false);
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose()
        {
            GhostPlaybackLogic.ResetVesselExistsOverride();
            ParsekLog.ResetTestOverrides();
            Reset();
        }

        private static void Reset()
        {
            RecordingStore.ResetForTesting();
            JoinedFlight.ResetForTesting();
            GhostPlaybackLogic.ResetForTesting();
            RewindContext.ResetForTesting();
            ParsekScenario.SetInstanceForTesting(null);
            EffectiveState.ResetCachesForTesting();
            SavedFlightHold.ResetForTesting();
        }

        /// <summary>The ship is launched and ends its first mission in orbit at 200; the later one starts
        /// at <paramref name="laterStart"/>.</summary>
        private void Fly(double laterStart, bool marked = false, TerminalState left = TerminalState.Orbiting,
            string laterGuid = Guid)
        {
            first = Add("first", 100, 200, Guid, "Prelaunch", left);
            later = Add("later", laterStart, laterStart + 500, laterGuid, "Orbiting", TerminalState.Orbiting);
            if (marked)
                first.TerminalSpawnSupersededByRecordingId = "later";
            RecordingStore.BumpStateVersion();
            fi = 0;
            li = 1;
            Assert.Same(later, RecordingStore.CommittedRecordings[li]);
        }

        private static Recording Add(string id, double start, double end, string guid, string situation, TerminalState terminal)
        {
            Recording rec = ContinuationCoastSwitchChildTests.Ended(id, start, end, guid);
            rec.TreeId = "tree-" + id;
            rec.MergeState = MergeState.Immutable;
            rec.StartSituation = situation;
            rec.StartBodyName = "Mun";
            rec.LaunchSiteName = situation == "Prelaunch" ? "Launch Pad" : null;
            rec.StartResources = rec.EndResources = new Dictionary<string, ResourceAmount>
            {
                ["LiquidFuel"] = new ResourceAmount { amount = 80.0, maxAmount = 100.0 },
            };
            rec.TerminalStateValue = terminal;
            var tree = new RecordingTree { Id = rec.TreeId, TreeName = id, RootRecordingId = id, ActiveRecordingId = id };
            tree.AddOrReplaceRecording(rec);
            RecordingStore.AddRecordingWithTreeForTesting(rec, rec.TreeId);
            RecordingStore.CommittedTrees.RemoveAll(t => t.Id == tree.Id);
            RecordingStore.AddCommittedTreeForTesting(tree);
            return rec;
        }

        private static TrajectoryPlaybackFlags Flags(Recording rec)
            => new TrajectoryPlaybackFlags { recordingId = rec.RecordingId, needsSpawn = false, chainEndUT = rec.EndUT };

        private int Next(Func<int, bool> drawn) => GhostPlaybackLogic.FindNextWatchTarget(
            first, RecordingStore.CommittedRecordings, RecordingStore.CommittedTrees, drawn);

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void AStretchNobodyRecorded_TheShipCoastsAndTheWatchGoesOnWithTheLaterMission(bool marked)
        {
            Fly(1082, marked);
            double ut = 201.0;
            float now = 10f;
            bool laterDrawn = false;
            var calls = new List<string>();
            GhostPlaybackEngine engine = ContinuationCoastSwitchChildTests.MakeEngine();
            ParsekPlaybackPolicy policy = ContinuationCoastSwitchChildTests.MakePolicy(
                engine, () => ut, () => now, () => fi, calls, () => laterDrawn);
            engine.ghostStates[fi] = new GhostPlaybackState { vesselName = first.VesselName };

            engine.RunPastEndFrameTailForTesting(fi, first, Flags(first), ut, queueCompletion: true);

            Assert.True(policy.continuationCoasts.ContainsKey("first"));
            Assert.Contains(logLines, l => l.Contains("Watch hold extended: the watched ghost coasts")
                && l.Contains("until=1082.0") && l.Contains("id=later"));
            Assert.DoesNotContain(calls, c => c.StartsWith("endhold:", StringComparison.Ordinal));
            for (ut = 300.0; ut < 1000.0; ut += 200.0)
            {
                now += 1f;
                policy.UpdateContinuationCoasts();
            }
            Assert.DoesNotContain(calls, c => c.StartsWith("transfer:", StringComparison.Ordinal) || c == "exit-watch" || c == "spawn");

            ut = 1082.5;
            laterDrawn = true;
            policy.UpdateContinuationCoasts();
            policy.UpdateContinuationCoasts();
            Assert.Equal(new[] { "transfer:" + li }, calls.FindAll(c => c.StartsWith("transfer:", StringComparison.Ordinal)));
            Assert.False(engine.HasGhost(fi));
        }

        [Fact]
        public void NoStretchBetween_TheWatchGoesStraightOn_AndWaitsForAGhostNotBuiltYet()
        {
            Fly(200);
            Assert.Equal(li, Next(i => i == li));
            Assert.Equal(-1, Next(i => false));
            Assert.True(GhostPlaybackLogic.TryGetPendingWatchActivationUT(first, RecordingStore.CommittedRecordings,
                RecordingStore.CommittedTrees, i => false, out double startUT));
            Assert.Equal(200.0, startUT, 3);
        }

        [Fact]
        public void AShipOfAnotherLaunch_IsNotFollowed_AndTheRealShipComes()
        {
            Fly(1082, laterGuid: "cccccccc-0000-0000-0000-00000000000c");
            first.VesselSnapshot = new ConfigNode("VESSEL");
            Assert.Equal(-1, Next(i => i == li));
            Assert.False(GhostPlaybackLogic.LaterFlightOwnsTheEnd(first));
            Assert.False(GhostPlaybackLogic.TryRejectSpawnForRecordingState(first, false, out _));
        }

        // One ship, one real vessel: at the end of the flight, not where its first mission ended.
        [Theory]
        [InlineData(TerminalState.Orbiting)]
        [InlineData(TerminalState.Landed)]
        public void NoRealShipComesAtTheSeam_TheOneAtTheEndDoes(TerminalState left)
        {
            Fly(1082, left: left);
            first.VesselSnapshot = later.VesselSnapshot = new ConfigNode("VESSEL");
            bool joined = JoinedFlight.SeamAfter(first) != null;
            Assert.Equal(left == TerminalState.Orbiting, joined); // a landed ship does not start again in orbit
            Assert.Equal(joined, GhostPlaybackLogic.TryRejectSpawnForRecordingState(first, false, out string reason));
            if (joined)
                Assert.Equal(SpawnRejectReasonText.SupersededBy("later"), reason);
            Assert.False(GhostPlaybackLogic.TryRejectSpawnForRecordingState(later, false, out _));
            Assert.Equal(!joined, GhostPlaybackLogic.IsFinalSpawnSegment(first));
            Assert.Equal(joined, RewindSpawnScope.IsEndSpawnRefusedRegardless(
                first, RecordingStore.CommittedRecordings, out _));
        }

        // Between its missions the ship waits as one that a later flight of its own mission takes on (with the mark).
        [Theory]
        [InlineData(true, false)]
        [InlineData(false, false)]
        [InlineData(false, true)]
        public void BetweenItsMissions_RoutesWaitForIt_AndWarpToRealGoesToItsLastEnd(bool marked, bool landed)
        {
            const double gapUT = 600.0;
            Fly(1082, marked, landed ? TerminalState.Landed : TerminalState.Orbiting);
            if (landed)
            {
                later.StartSituation = "Landed";
                RecordingStore.BumpStateVersion();
            }
            first.VesselSnapshot = later.VesselSnapshot = new ConfigNode("VESSEL");

            Assert.True(SavedFlightHold.IsHeld(first.VesselPersistentId, Guid, 0u, gapUT, null, out SavedFlightHold.Answer hold));
            Assert.Equal(1582.0, hold.UntilUT, 6);
            Assert.Equal("later", hold.RecordingId);

            NearbySpawnTarget target = NearbySpawnTargetResolver.Resolve(first, r => null, id => null,
                r => GhostPlaybackLogic.IsNearbySpawnCandidateEligible(r, gapUT, null),
                ParsekFlightSpawnHost.FindSuccessor, r => NeverRealReason.NothingLeft);
            Assert.Same(later, target.Recording);
            Assert.Equal(NeverRealReason.None, target.NeverReal);
            Assert.Equal(1582.0, GhostPlaybackLogic.BecomesRealAtUT(target.Recording), 6);

            Assert.True(GhostPlaybackLogic.WaitsPastItsEnd(first, gapUT));
            Assert.Equal(landed, GhostMapPresence.WaitsWhereItLanded(first, gapUT, out _));
            Assert.False(GhostMapPresence.WaitsWhereItLanded(first, 1083.0, out _));
        }

        [Fact]
        public void TheMapAndCommNet_KeepTheShipUntilTheLaterMissionStarts()
        {
            Fly(1082);
            first.VesselSnapshot = new ConfigNode("VESSEL");
            IReadOnlyList<Recording> rows = RecordingStore.CommittedRecordings;
            Assert.False(ParsekPlaybackPolicy.ShouldRetainMapPresenceForTerminalRealSpawn(first, false));
            Assert.True(ParsekPlaybackPolicy.ShouldRetainMapPresenceForContinuationHold(
                first, false, false, 600, rows, out double until, out string carrier));
            Assert.Equal(1082.0, until, 6);
            Assert.Equal("later", carrier);
            Assert.False(GhostMapPresence.TryDecideSuccessorTookOverPastEnd(first, 600, rows, out _, out _));
            Assert.True(GhostMapPresence.TryDecideSuccessorTookOverPastEnd(first, 1083, rows, out _, out _));

            var input = new GhostCommNetEligibilityInput
            {
                HasRecordingId = true, HasRenderableData = true, ActivationStartUT = 100, EndUT = 200, ChainEndUT = 200,
            };
            GhostCommNetMath.ApplyContinuationHold(ref input, first, rows, null, false, r => false, "FLIGHT", null, null);
            Assert.True(input.HasContinuationHold);
            Assert.Equal(1082.0, input.ContinuationHoldUntilUT, 6);
        }

        // The ghost is carried on for the frames until the next one is drawn, and the far watch's camera with it.
        [Theory]
        [InlineData(200.0, 1)]
        [InlineData(1082.0, 0)]
        public void TheSeamIsCarriedOver_OnlyWhereNoTimePasses(double laterStart, int links)
        {
            Fly(laterStart);
            List<SeamCarryLink> found = SeamCarry.BuildLinks(RecordingStore.CommittedRecordings, null, JoinedFlight.SeamAfter);
            Assert.Equal(links, found.Count);
            if (links > 0)
                Assert.Equal(new[] { li }, found[0].Successors);
            // A loop's windows are built without it.
            Assert.Empty(SeamCarry.BuildLinks(RecordingStore.CommittedRecordings));
        }

        // A loop's own follow goes on only to the members of its unit, by the same launch id, so a loop of
        // the first mission alone never leads the camera into the later one.
        [Fact]
        public void ALoopUnit_AsksForNoBranchAtTheSeam()
        {
            Fly(200);
            Assert.Equal(-1, GhostPlaybackLogic.FindUnitBranchWatchTarget(first, RecordingStore.CommittedRecordings,
                RecordingStore.CommittedTrees, i => true, null, Guid));
        }
    }
}
