using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.Serialization;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Map icons step 10 (todo MAP-ICON-LOOP-GROUPS), flight: a mission loop unit member's map
    /// vessel survives the engine's ghost destroy at its window exit (kept Hidden through the
    /// pause, the same pid), comes back when the engine re-creates the ghost, and is released
    /// only when the keep stops holding (loop off, playback off, a Re-Fly suppression).
    /// </summary>
    [Collection("Sequential")]
    public class LoopMapVesselKeepTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public LoopMapVesselKeepTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            RecordingStore.ResetForTesting();
            GhostPlaybackLogic.ResetForTesting();
            GhostMapPresence.ResetForTesting();
        }

        public void Dispose()
        {
            GhostMapPresence.ResetForTesting();
            GhostPlaybackLogic.ResetForTesting();
            RecordingStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
        }

        private static Vessel MakeVessel(uint pid)
        {
            var v = (Vessel)FormatterServices.GetUninitializedObject(typeof(Vessel));
            FieldInfo cachedPtr = typeof(UnityEngine.Object).GetField(
                "m_CachedPtr", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(cachedPtr);
            cachedPtr.SetValue(v, new IntPtr(1));
            v.persistentId = pid;
            v.vesselName = "Ghost: Looper";
            v.vesselType = VesselType.Ship;
            return v;
        }

        // One unit member [100, 900] on a 2000 s cadence: live 2300 replays it at 300 (in its
        // window), live 1500 is the wait between cycles (out of its window).
        private static GhostPlaybackLogic.LoopUnitSet OneMemberUnit()
        {
            var unit = new GhostPlaybackLogic.LoopUnit(
                0, new[] { 0 }, spanStartUT: 100, spanEndUT: 900,
                cadenceSeconds: 2000, phaseAnchorUT: 100);
            return new GhostPlaybackLogic.LoopUnitSet(
                new Dictionary<int, GhostPlaybackLogic.LoopUnit> { { 0, unit } },
                new Dictionary<int, int> { { 0, 0 } });
        }

        private static Recording Member()
        {
            var rec = new Recording
            {
                RecordingId = "looper",
                VesselName = "Looper",
                TerminalStateValue = TerminalState.Orbiting,
            };
            rec.Points.Add(new TrajectoryPoint { ut = 100.0, bodyName = "Kerbin", altitude = 80000.0 });
            rec.Points.Add(new TrajectoryPoint { ut = 900.0, bodyName = "Kerbin", altitude = 90000.0 });
            return rec;
        }

        private Recording KeptSetup(double liveUT)
        {
            Recording rec = Member();
            RecordingStore.AddCommittedInternal(rec);
            GhostMapPresence.TrackRecordingGhostVesselForTesting(0, MakeVessel(7070u));
            GhostMapPresence.flightLastMapOrbitByIndex[0] = ("Kerbin", 700000.0, 0.01);
            GhostMapPresence.CurrentUTNow = () => liveUT;
            return rec;
        }

        // ---------- pure decisions ----------

        [Theory]
        // hide, hasVessel, playback, suppressed, mapHidden, expected
        [InlineData("OutOfWindow", true, true, false, true, true)]
        [InlineData("OutOfWindow", true, true, false, false, false)] // the map clock still shows it
        [InlineData("CycleRebuild", true, true, false, false, true)]
        [InlineData("None", true, true, false, true, false)]
        [InlineData("OutOfWindow", false, true, false, true, false)]
        [InlineData("OutOfWindow", true, false, false, true, false)]
        [InlineData("OutOfWindow", true, true, true, true, false)]
        public void ShouldKeepMapVesselOnGhostDestroyed_TruthTable(
            string hide, bool hasVessel, bool playback, bool suppressed, bool mapHidden, bool expected)
        {
            Assert.Equal(expected, GhostMapPresence.ShouldKeepMapVesselOnGhostDestroyed(
                (LoopGhostHide)Enum.Parse(typeof(LoopGhostHide), hide), hasVessel, playback, suppressed, mapHidden));
        }

        [Theory]
        // hasVessel, unitMember, playback, suppressed, expected (null = kept)
        [InlineData(true, true, true, false, null)]
        [InlineData(false, true, true, false, "kept-vessel-gone")]
        [InlineData(true, false, true, false, "loop-ended")]
        [InlineData(true, true, false, false, "playback-disabled")]
        [InlineData(true, true, true, true, "session-suppressed subtree")]
        public void DecideLoopKeptMapVesselRelease_TruthTable(
            bool hasVessel, bool unitMember, bool playback, bool suppressed, string expected)
        {
            Assert.Equal(expected, GhostMapPresence.DecideLoopKeptMapVesselRelease(
                hasVessel, unitMember, playback, suppressed));
        }

        // ---------- the destroy keeps, the create re-shows ----------

        [UnityEntryFact]
        public void GhostDestroyAtWindowExit_KeepsTheMapVesselHidden()
        {
            KeptSetup(liveUT: 1500.0);

            GhostMapPresence.HandleFlightGhostDestroyedMapPresence(0, LoopGhostHide.OutOfWindow, OneMemberUnit());

            Assert.Equal(7070u, GhostMapPresence.GetGhostVesselPidForRecording(0));
            Assert.Contains(0, GhostMapPresence.flightLoopKeptMapVessels);
            // Its orbit store stays: the reseed pass re-drives it in its next window.
            Assert.True(GhostMapPresence.flightLastMapOrbitByIndex.ContainsKey(0));
            Assert.Contains(logLines, l => l.Contains("Loop member map vessel kept at ghost destroy: #0")
                && l.Contains("pid=7070 hide=OutOfWindow mapHidden=True"));
            Assert.Contains(logLines, l => l.Contains("Loop member map vessel kept hidden: #0")
                && l.Contains("pass=flight-ghost-destroyed reason=mission-loop-out-of-window"));
            Assert.DoesNotContain(logLines, l => l.Contains("[GhostMap] destroy:"));
        }

        [UnityEntryFact]
        public void GhostCreateOfTheNextWindow_ReshowsTheSameVessel()
        {
            Recording rec = KeptSetup(liveUT: 1500.0);
            GhostMapPresence.HandleFlightGhostDestroyedMapPresence(0, LoopGhostHide.OutOfWindow, OneMemberUnit());
            GhostMapPresence.CurrentUTNow = () => 2300.0;

            GhostMapPresence.HandleFlightGhostCreatedMapPresence(
                new GhostLifecycleEvent { Index = 0, Trajectory = rec }, OneMemberUnit());

            Assert.Equal(7070u, GhostMapPresence.GetGhostVesselPidForRecording(0));
            Assert.DoesNotContain(0, GhostMapPresence.flightLoopKeptMapVessels);
            Assert.False(GhostMapPresence.flightPendingMapVessels.ContainsKey(0));
            Assert.Contains(logLines, l => l.Contains("Loop member map vessel re-shown at ghost create: #0 pid=7070"));
        }

        [Fact]
        public void TryReshow_NotKept_False()
        {
            Assert.False(GhostMapPresence.TryReshowLoopKeptMapVessel(3));
        }

        [UnityEntryFact]
        public void SweepKeepsAMemberWhoseLoopGoesOn_AndDropsAnEntryWhoseVesselWent()
        {
            KeptSetup(liveUT: 1500.0);
            GhostMapPresence.HandleFlightGhostDestroyedMapPresence(0, LoopGhostHide.OutOfWindow, OneMemberUnit());

            GhostMapPresence.RunFlightLoopKeptMapVesselSweep(OneMemberUnit());
            Assert.Contains(0, GhostMapPresence.flightLoopKeptMapVessels);
            Assert.Equal(7070u, GhostMapPresence.GetGhostVesselPidForRecording(0));

            // Another path removed the vessel: the entry goes with no second removal.
            var byIndex = (Dictionary<int, Vessel>)typeof(GhostMapPresence)
                .GetField("vesselsByRecordingIndex", BindingFlags.NonPublic | BindingFlags.Static)
                .GetValue(null);
            byIndex.Remove(0);
            GhostMapPresence.RunFlightLoopKeptMapVesselSweep(OneMemberUnit());
            Assert.Empty(GhostMapPresence.flightLoopKeptMapVessels);
            Assert.Contains(logLines, l => l.Contains("Kept loop member map vessel entry dropped: #0 reason=kept-vessel-gone"));
        }

        [UnityEntryFact]
        public void SweepReleasesAKeptVesselOnceItsLoopEnded()
        {
            KeptSetup(liveUT: 1500.0);
            GhostMapPresence.HandleFlightGhostDestroyedMapPresence(0, LoopGhostHide.OutOfWindow, OneMemberUnit());

            // The loop was turned off: the member is in no unit any more.
            GhostMapPresence.RunFlightLoopKeptMapVesselSweep(GhostPlaybackLogic.LoopUnitSet.Empty);

            Assert.Empty(GhostMapPresence.flightLoopKeptMapVessels);
            Assert.Equal(0u, GhostMapPresence.GetGhostVesselPidForRecording(0));
            Assert.False(GhostMapPresence.flightLastMapOrbitByIndex.ContainsKey(0));
            Assert.Contains(logLines, l => l.Contains("Kept loop member map vessel released: #0 reason=loop-ended"));
            Assert.Contains(logLines, l => l.Contains("[GhostMap] destroy:") && l.Contains("reason=loop-ended"));
        }

        [UnityEntryFact]
        public void GhostDestroyStillInTheMapWindow_RemovesAsBefore()
        {
            // The engine hid the member (a descent hand-off) where the map clock still shows it:
            // the vessel goes, the placement pass would otherwise draw a second icon.
            KeptSetup(liveUT: 2300.0);

            GhostMapPresence.HandleFlightGhostDestroyedMapPresence(0, LoopGhostHide.OutOfWindow, OneMemberUnit());

            Assert.Equal(0u, GhostMapPresence.GetGhostVesselPidForRecording(0));
            Assert.Empty(GhostMapPresence.flightLoopKeptMapVessels);
            Assert.Contains(logLines, l => l.Contains("Loop member map vessel not kept at ghost destroy: #0")
                && l.Contains("mapHidden=False"));
            Assert.Contains(logLines, l => l.Contains("[GhostMap] destroy:") && l.Contains("reason=ghost-destroyed"));
        }

        [UnityEntryFact]
        public void CycleRebuild_KeepsTheVesselInItsWindow()
        {
            KeptSetup(liveUT: 2300.0);

            GhostMapPresence.HandleFlightGhostDestroyedMapPresence(0, LoopGhostHide.CycleRebuild, OneMemberUnit());

            Assert.Equal(7070u, GhostMapPresence.GetGhostVesselPidForRecording(0));
            Assert.Contains(0, GhostMapPresence.flightLoopKeptMapVessels);
            Assert.DoesNotContain(logLines, l => l.Contains("Loop member map vessel kept hidden: #0"));
        }

        [UnityEntryFact]
        public void PlainGhostDestroy_RemovesTheVessel()
        {
            KeptSetup(liveUT: 1500.0);

            GhostMapPresence.HandleFlightGhostDestroyedMapPresence(0, LoopGhostHide.None, OneMemberUnit());

            Assert.Equal(0u, GhostMapPresence.GetGhostVesselPidForRecording(0));
            Assert.Empty(GhostMapPresence.flightLoopKeptMapVessels);
        }

        [Fact]
        public void KeptSet_ShiftsWithTheCommittedList()
        {
            GhostMapPresence.flightLoopKeptMapVessels.Add(3);
            GhostMapPresence.flightLoopKeptMapVessels.Add(5);

            GhostMapPresence.ReindexPresenceAfterDelete(4);
            Assert.Equal(new[] { 3, 4 }, Sorted(GhostMapPresence.flightLoopKeptMapVessels));
            GhostMapPresence.ReindexPresenceAfterInsert(0);
            Assert.Equal(new[] { 4, 5 }, Sorted(GhostMapPresence.flightLoopKeptMapVessels));
        }

        private static int[] Sorted(HashSet<int> set)
        {
            var list = new List<int>(set);
            list.Sort();
            return list.ToArray();
        }

        // ---------- flight chain re-point in a loop replay ----------

        // HEAD [100, 200] and TIP [200, 300] of one chain, each looping on its own clock every
        // 1000 s, the vessel live on <paramref name="owner"/>.
        private GhostPlaybackLogic.LoopUnitSet LoopedChain(int owner, out Recording head, out Recording tip)
        {
            head = ChainMember("head", 0, 100.0, 200.0);
            tip = ChainMember("tip", 1, 200.0, 300.0);
            RecordingStore.AddCommittedInternal(head);
            RecordingStore.AddCommittedInternal(tip);
            GhostMapPresence.TrackRecordingGhostVesselForTesting(owner, MakeVessel(4242u));
            GhostMapPresence.flightChainMapOwner["chain-a"] = owner;
            return GhostPlaybackLogic.LoopUnitSet.Empty.WithStandaloneLoopSource(
                new List<IPlaybackTrajectory> { head, tip });
        }

        private static Recording ChainMember(string id, int chainIndex, double startUT, double endUT)
        {
            var rec = new Recording
            {
                RecordingId = id,
                VesselName = "Kerbal X",
                ChainId = "chain-a",
                ChainIndex = chainIndex,
                ChainBranch = 0,
                TerminalStateValue = TerminalState.Orbiting,
                LoopPlayback = true,
                LoopIntervalSeconds = 1000.0,
                LoopTimeUnit = LoopTimeUnit.Sec,
            };
            rec.Points.Add(new TrajectoryPoint { ut = startUT, bodyName = "Kerbin", altitude = 1000.0 });
            rec.Points.Add(new TrajectoryPoint { ut = endUT, bodyName = "Kerbin", altitude = 2000.0 });
            return rec;
        }

        [UnityEntryFact]
        public void FlightLoopSeam_RepointsTheChainVesselWithTheLoopShift()
        {
            var units = LoopedChain(owner: 0, out _, out Recording tip);
            GhostMapPresence.flightLoopKeptMapVessels.Add(0);

            // Live 1250: the HEAD is in its pause, the TIP replays at 250 (shift 1000).
            GhostMapPresence.ChainRepointDecision d = GhostMapPresence.TryRepointChainMapVessel(
                1, new GhostMapPresence.PendingMapVessel(tip, false, null), tip,
                GhostMapPresence.TrackingStationGhostSource.Placed, default(OrbitSegment), tip.Points[0],
                250.0, 1000.0, 1250.0, units);

            Assert.Equal(GhostMapPresence.ChainRepointDecision.Repoint, d);
            Assert.Equal(4242u, GhostMapPresence.GetGhostVesselPidForRecording(1));
            Assert.Equal(0u, GhostMapPresence.GetGhostVesselPidForRecording(0));
            Assert.Equal(1, GhostMapPresence.flightChainMapOwner["chain-a"]);
            Assert.Empty(GhostMapPresence.flightLoopKeptMapVessels);
            Assert.True(GhostMapPresence.flightPlacedMapVessels.ContainsKey(1));
            Assert.Contains(logLines, l => l.Contains("Chain map vessel re-pointed: pid=4242 #0 head -> #1 tip chain=chain-a")
                && l.Contains("loop=True ownerInWindow=False loopShift=1000.0"));
            Assert.DoesNotContain(logLines, l => l.Contains("chain-segment-replaced"));
        }

        [UnityEntryFact]
        public void FlightLoopSeam_EarlierPieceWaitsWhileTheOwnerFlies()
        {
            LoopedChain(owner: 1, out Recording head, out _);

            // No loop source: the TIP owner reads as in its window, so the earlier HEAD waits.
            GhostMapPresence.ChainRepointDecision d = GhostMapPresence.TryRepointChainMapVessel(
                0, new GhostMapPresence.PendingMapVessel(head, false, null), head,
                GhostMapPresence.TrackingStationGhostSource.Placed, default(OrbitSegment), head.Points[0],
                150.0, 1000.0, 1150.0, GhostPlaybackLogic.LoopUnitSet.Empty);

            Assert.Equal(GhostMapPresence.ChainRepointDecision.Wait, d);
            Assert.Equal(4242u, GhostMapPresence.GetGhostVesselPidForRecording(1));
            Assert.Equal(1, GhostMapPresence.flightChainMapOwner["chain-a"]);
            Assert.Contains(logLines, l => l.Contains("Chain map vessel re-point waits: #0 for #1 still in its loop window chain=chain-a"));
        }

        // ---------- a next piece that had no map source at its start ----------

        private static Recording PlainChainMember(string id, int chainIndex, double startUT, double endUT)
        {
            Recording rec = ChainMember(id, chainIndex, startUT, endUT);
            rec.LoopPlayback = false;
            return rec;
        }

        private void SeamWithPendingNextPiece(double nowUT, out Recording next)
        {
            Recording ended = PlainChainMember("ended", 0, 100.0, 200.0);
            next = PlainChainMember("next", 1, 200.0, 300.0);
            RecordingStore.AddCommittedInternal(ended);
            RecordingStore.AddCommittedInternal(next);
            GhostMapPresence.TrackRecordingGhostVesselForTesting(0, MakeVessel(4242u));
            GhostMapPresence.flightChainMapOwner["chain-a"] = 0;
            GhostMapPresence.flightPendingMapVessels[1] =
                new GhostMapPresence.PendingMapVessel(next, false, null);
            GhostMapPresence.CurrentUTNow = () => nowUT;
        }

        [UnityEntryFact]
        public void EndedPiece_HandsItsMapVesselToTheWaitingNextPiece()
        {
            SeamWithPendingNextPiece(200.1, out _);

            GhostMapPresence.HandleFlightGhostDestroyedMapPresence(
                0, LoopGhostHide.None, GhostPlaybackLogic.LoopUnitSet.Empty);

            Assert.Equal(4242u, GhostMapPresence.GetGhostVesselPidForRecording(1));
            Assert.Equal(0u, GhostMapPresence.GetGhostVesselPidForRecording(0));
            Assert.Equal(1, GhostMapPresence.flightChainMapOwner["chain-a"]);
            Assert.Empty(GhostMapPresence.flightPendingMapVessels);
            Assert.Contains(logLines, l => l.Contains(
                "Chain map vessel at the end of piece #0: pid=4242 next piece #1 pending, handed over"));
            Assert.DoesNotContain(logLines, l => l.Contains("[GhostMap] destroy:"));
        }

        [UnityEntryFact]
        public void EndedPiece_WhoseNextPieceHasNoSourceYet_LosesItsMapVesselAsBefore()
        {
            SeamWithPendingNextPiece(200.1, out Recording next);
            next.Points.Clear();

            GhostMapPresence.HandleFlightGhostDestroyedMapPresence(
                0, LoopGhostHide.None, GhostPlaybackLogic.LoopUnitSet.Empty);

            Assert.Equal(0u, GhostMapPresence.GetGhostVesselPidForRecording(0));
            Assert.Equal(0u, GhostMapPresence.GetGhostVesselPidForRecording(1));
            Assert.True(GhostMapPresence.flightPendingMapVessels.ContainsKey(1));
            Assert.Contains(logLines, l => l.Contains("next piece #1 pending, no map source yet, the vessel goes"));
        }

        // A vessel number is saved in the craft file, so every launch of a craft has it. catches: the end of another
        // launch's ghost taking the icon and orbit of the ship that waits for a later flight; nothing builds it again.
        [UnityEntryFact]
        public void EndedGhost_OfAnotherLaunchOfTheCraft_LeavesTheWaitingShipsStandIn()
        {
            const string waiting = "aaaaaaaa00000000000000000000000a", other = "bbbbbbbb00000000000000000000000b";
            Recording otherLaunch = PlainChainMember("other-launch", 0, 100.0, 200.0);
            otherLaunch.VesselPersistentId = 77u;
            otherLaunch.RecordedVesselGuid = other;
            RecordingStore.AddCommittedInternal(otherLaunch);
            GhostMapPresence.CurrentUTNow = () => 200.1;
            GhostMapPresence.TrackChainStandInForTesting(77u, waiting, MakeVessel(4343u));

            GhostMapPresence.HandleFlightGhostDestroyedMapPresence(
                0, LoopGhostHide.None, GhostPlaybackLogic.LoopUnitSet.Empty);
            Assert.True(!ReferenceEquals(GhostMapPresence.GetGhostVessel(77u), null));
            Assert.Contains(logLines, l => l.Contains("Map stand-in kept: chain=77") && l.Contains("other-launch"));

            // The ship's own recording, or one whose launch is not known, takes it along as before.
            otherLaunch.RecordedVesselGuid = waiting;
            Assert.Equal(77u, GhostMapPresence.ChainStandInPidOf(otherLaunch));
            otherLaunch.RecordedVesselGuid = null;
            Assert.Equal(77u, GhostMapPresence.ChainStandInPidOf(otherLaunch));
        }

        [Fact]
        public void FindPendingChainSuccessor_TakesTheNearestLaterPieceOfTheSameChain()
        {
            Recording otherChain = PlainChainMember("o", 1, 200.0, 300.0);
            otherChain.ChainId = "chain-b";
            Recording otherBranch = PlainChainMember("p", 1, 200.0, 300.0);
            otherBranch.ChainBranch = 1;
            var list = new List<Recording>
            {
                PlainChainMember("a", 0, 0.0, 100.0), PlainChainMember("b", 1, 100.0, 200.0),
                PlainChainMember("c", 2, 200.0, 300.0), PlainChainMember("d", 3, 300.0, 400.0),
                otherChain, otherBranch,
            };

            Assert.Equal(2, GhostMapPresence.FindPendingChainSuccessor(1, new[] { 3, 2, 0 }, list));
            Assert.Equal(-1, GhostMapPresence.FindPendingChainSuccessor(2, new[] { 0, 1, 2 }, list));
            Assert.Equal(-1, GhostMapPresence.FindPendingChainSuccessor(0, new[] { 4, 5, 99 }, list));
            Assert.Equal(-1, GhostMapPresence.FindPendingChainSuccessor(9, new[] { 1 }, list));
        }
    }
}
