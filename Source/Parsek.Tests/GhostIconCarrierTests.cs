using System;
using System.Collections.Generic;
using Parsek.Patches;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Map icons step 10: one map icon per replayed vessel. The carrier decision
    /// (<see cref="GhostIconCarrier"/>) hides a looped member outside its window and every member
    /// of a group but its carrier; the list filter drops those ghosts from the Tracking Station
    /// rows and the map filter counts; a target or camera on a ghost that becomes Hidden follows
    /// its replayed vessel to the carrier or is cleared.
    /// </summary>
    [Collection("Sequential")]
    public class GhostIconCarrierTests : IDisposable
    {
        public GhostIconCarrierTests()
        {
            GhostIconPlacement.ResetForTesting();
        }

        public void Dispose()
        {
            GhostIconPlacement.ResetForTesting();
        }

        // "chain:<id>" / "descent:<owner>" / null, the spelling GroupKey.ToString writes.
        private static GhostIconCarrier.GroupKey G(string group)
        {
            if (group == null)
                return GhostIconCarrier.GroupKey.None;
            if (group.StartsWith("chain:", StringComparison.Ordinal))
                return GhostIconCarrier.GroupKey.Chain(group.Substring("chain:".Length));
            if (group.StartsWith("descent:", StringComparison.Ordinal))
                return GhostIconCarrier.GroupKey.Descent(int.Parse(group.Substring("descent:".Length)));
            throw new ArgumentException("unknown group spelling: " + group);
        }

        private static GhostIconCarrier.Member M(uint pid, int idx, string group, bool inWindow = true)
        {
            return new GhostIconCarrier.Member { Pid = pid, RecordingIndex = idx, GroupKey = G(group), InWindow = inWindow };
        }

        private static Dictionary<GhostIconCarrier.GroupKey, GhostIconCarrier.GroupTally> NewScratch()
        {
            return new Dictionary<GhostIconCarrier.GroupKey, GhostIconCarrier.GroupTally>(
                GhostIconCarrier.GroupKeyComparer.Instance);
        }

        // The carriers come back spelled as the log lines spell a group.
        private static Dictionary<uint, GhostIconGroupVisibility> Decide(
            List<GhostIconCarrier.Member> members, int descent, out Dictionary<string, uint> carriers, out int contested)
        {
            var result = new Dictionary<uint, GhostIconGroupVisibility>();
            var byKey = new Dictionary<GhostIconCarrier.GroupKey, uint>(GhostIconCarrier.GroupKeyComparer.Instance);
            contested = GhostIconCarrier.Decide(members, descent, result, byKey, NewScratch());
            carriers = new Dictionary<string, uint>();
            foreach (var kv in byKey)
                carriers.Add(kv.Key.ToString(), kv.Value);
            return result;
        }

        // ---- group key ----

        [Fact]
        public void GroupKey_OnlyALoopReplayGroups()
        {
            Assert.True(GhostIconCarrier.ResolveGroupKey(false, "c1", true, 3).IsNone);
            Assert.Equal("chain:c1", GhostIconCarrier.ResolveGroupKey(true, "c1", false, 3).ToString());
            Assert.Equal("chain:c1", GhostIconCarrier.ResolveGroupKey(true, "c1", true, 3).ToString());
            Assert.Equal("descent:3", GhostIconCarrier.ResolveGroupKey(true, null, true, 3).ToString());
            Assert.Equal("descent:3", GhostIconCarrier.ResolveGroupKey(true, "", true, 3).ToString());
            Assert.True(GhostIconCarrier.ResolveGroupKey(true, null, false, 3).IsNone);
        }

        [Fact]
        public void GroupKey_EqualityByKindAndValue()
        {
            var cmp = GhostIconCarrier.GroupKeyComparer.Instance;
            // Two distinct string instances of one chain id are one group.
            string a = new string(new[] { 'k', '1' });
            string b = new string(new[] { 'k', '1' });
            Assert.True(cmp.Equals(GhostIconCarrier.GroupKey.Chain(a), GhostIconCarrier.GroupKey.Chain(b)));
            Assert.Equal(cmp.GetHashCode(GhostIconCarrier.GroupKey.Chain(a)), cmp.GetHashCode(GhostIconCarrier.GroupKey.Chain(b)));
            Assert.False(cmp.Equals(GhostIconCarrier.GroupKey.Chain("1"), GhostIconCarrier.GroupKey.Descent(1)));
            Assert.False(cmp.Equals(GhostIconCarrier.GroupKey.Descent(1), GhostIconCarrier.GroupKey.Descent(2)));
            Assert.False(cmp.Equals(GhostIconCarrier.GroupKey.Chain("a"), GhostIconCarrier.GroupKey.Chain("b")));
            Assert.True(cmp.Equals(GhostIconCarrier.GroupKey.None, default(GhostIconCarrier.GroupKey)));
        }

        [Fact]
        public void Decide_ReusedScratchDoesNotCarryAnEarlierCallsGroups()
        {
            var scratch = NewScratch();
            var result = new Dictionary<uint, GhostIconGroupVisibility>();
            var carriers = new Dictionary<GhostIconCarrier.GroupKey, uint>(GhostIconCarrier.GroupKeyComparer.Instance);
            var first = new List<GhostIconCarrier.Member> { M(10, 4, "chain:k"), M(11, 5, "chain:k") };
            Assert.Equal(1, GhostIconCarrier.Decide(first, -1, result, carriers, scratch));

            var second = new List<GhostIconCarrier.Member> { M(20, 1, "chain:k") };
            Assert.Equal(0, GhostIconCarrier.Decide(second, -1, result, carriers, scratch));
            Assert.Single(result);
            Assert.Equal(GhostIconGroupVisibility.Shown, result[20]);
            Assert.Single(carriers);
            Assert.Equal(20u, carriers[G("chain:k")]);
        }

        // ---- the carrier decision ----

        [Fact]
        public void Decide_ChainSeam_ShowsTheHigherIndexAndHidesTheOther()
        {
            // GS-13's cut: the outgoing and the incoming piece are both in window for a frame.
            var members = new List<GhostIconCarrier.Member> { M(10, 4, "chain:k"), M(11, 5, "chain:k") };
            var v = Decide(members, -1, out var carriers, out int contested);

            Assert.Equal(GhostIconGroupVisibility.CarrierHidden, v[10]);
            Assert.Equal(GhostIconGroupVisibility.Shown, v[11]);
            Assert.Equal(11u, carriers["chain:k"]);
            Assert.Equal(1, contested);
        }

        [Fact]
        public void Decide_OutOfWindowMemberIsLoopHiddenAndNeverCarries()
        {
            var members = new List<GhostIconCarrier.Member>
            {
                M(10, 4, "chain:k", inWindow: true),
                M(11, 5, "chain:k", inWindow: false),
                M(12, 9, null, inWindow: false),
            };
            var v = Decide(members, -1, out var carriers, out int contested);

            Assert.Equal(GhostIconGroupVisibility.Shown, v[10]);
            Assert.Equal(GhostIconGroupVisibility.LoopHidden, v[11]);
            Assert.Equal(GhostIconGroupVisibility.LoopHidden, v[12]);
            Assert.Equal(10u, carriers["chain:k"]);
            Assert.Equal(0, contested);
        }

        [Fact]
        public void Decide_NoMemberInWindow_GroupHasNoCarrier()
        {
            var members = new List<GhostIconCarrier.Member>
            {
                M(10, 4, "chain:k", inWindow: false),
                M(11, 5, "chain:k", inWindow: false),
            };
            var v = Decide(members, -1, out var carriers, out _);

            Assert.Equal(GhostIconGroupVisibility.LoopHidden, v[10]);
            Assert.Equal(GhostIconGroupVisibility.LoopHidden, v[11]);
            Assert.Empty(carriers);
        }

        [Fact]
        public void Decide_DescentCarrierBeatsAHigherIndex()
        {
            // The landing member (descent carrier #42) carries over a later chain piece #43 that
            // shares its window: the marker path's descent exemption, now on the map vessels.
            var members = new List<GhostIconCarrier.Member>
            {
                M(20, 42, "chain:k"), M(21, 43, "chain:k"),
            };
            var v = Decide(members, 42, out var carriers, out _);

            Assert.Equal(GhostIconGroupVisibility.Shown, v[20]);
            Assert.Equal(GhostIconGroupVisibility.CarrierHidden, v[21]);
            Assert.Equal(20u, carriers["chain:k"]);
        }

        [Fact]
        public void Decide_DescentCarrierOutOfWindow_FallsBackToTheHighestInWindow()
        {
            var members = new List<GhostIconCarrier.Member>
            {
                M(20, 42, "descent:7", inWindow: false), M(21, 40, "descent:7"), M(22, 41, "descent:7"),
            };
            var v = Decide(members, 42, out var carriers, out _);

            Assert.Equal(GhostIconGroupVisibility.LoopHidden, v[20]);
            Assert.Equal(GhostIconGroupVisibility.CarrierHidden, v[21]);
            Assert.Equal(GhostIconGroupVisibility.Shown, v[22]);
            Assert.Equal(22u, carriers["descent:7"]);
        }

        [Fact]
        public void Decide_UngroupedAndSeparateGroupsAreIndependent()
        {
            var members = new List<GhostIconCarrier.Member>
            {
                M(1, 1, null), M(2, 2, null), M(3, 3, "chain:a"), M(4, 4, "chain:b"),
            };
            var v = Decide(members, -1, out var carriers, out int contested);

            Assert.All(v.Values, x => Assert.Equal(GhostIconGroupVisibility.Shown, x));
            Assert.Equal(2, carriers.Count);
            Assert.Equal(0, contested);
        }

        [Fact]
        public void Decide_OrderDoesNotChangeTheAnswer()
        {
            var a = new List<GhostIconCarrier.Member> { M(1, 3, "chain:k"), M(2, 7, "chain:k"), M(3, 5, "chain:k") };
            var b = new List<GhostIconCarrier.Member> { a[2], a[0], a[1] };
            var va = Decide(a, -1, out var ca, out _);
            var vb = Decide(b, -1, out var cb, out _);

            Assert.Equal(ca["chain:k"], cb["chain:k"]);
            foreach (var kv in va)
                Assert.Equal(kv.Value, vb[kv.Key]);
            Assert.Equal(2u, ca["chain:k"]);
        }

        [Fact]
        public void Decide_ExactlyOneShownPerGroupWithAMemberInWindow()
        {
            var rnd = new Random(1234);
            for (int trial = 0; trial < 200; trial++)
            {
                var members = new List<GhostIconCarrier.Member>();
                int n = rnd.Next(1, 9);
                for (int i = 0; i < n; i++)
                {
                    string group = rnd.Next(3) == 0 ? null : "chain:" + rnd.Next(2);
                    members.Add(M((uint)(100 + i), rnd.Next(0, 20), group, rnd.Next(4) != 0));
                }
                int descent = rnd.Next(3) == 0 ? members[rnd.Next(n)].RecordingIndex : -1;
                var v = Decide(members, descent, out var carriers, out _);

                var shownPerGroup = new Dictionary<string, int>();
                foreach (var m in members)
                {
                    if (m.GroupKey.IsNone)
                    {
                        Assert.Equal(m.InWindow ? GhostIconGroupVisibility.Shown : GhostIconGroupVisibility.LoopHidden, v[m.Pid]);
                        continue;
                    }
                    if (v[m.Pid] == GhostIconGroupVisibility.Shown)
                    {
                        string key = m.GroupKey.ToString();
                        shownPerGroup.TryGetValue(key, out int c);
                        shownPerGroup[key] = c + 1;
                        Assert.Equal(carriers[key], m.Pid);
                    }
                }
                foreach (var kv in shownPerGroup)
                    Assert.Equal(1, kv.Value);
                Assert.Equal(carriers.Count, shownPerGroup.Count);
            }
        }

        [Fact]
        public void Decide_ClearsItsOutputsAndRejectsANullResult()
        {
            var result = new Dictionary<uint, GhostIconGroupVisibility> { { 99u, GhostIconGroupVisibility.LoopHidden } };
            var carriers = new Dictionary<GhostIconCarrier.GroupKey, uint>(GhostIconCarrier.GroupKeyComparer.Instance)
            {
                { G("chain:old"), 99u },
            };
            var scratch = NewScratch();
            scratch[G("chain:old")] = new GhostIconCarrier.GroupTally { Carrier = 0, InWindowCount = 3 };
            Assert.Equal(0, GhostIconCarrier.Decide(null, -1, result, carriers, scratch));
            Assert.Empty(result);
            Assert.Empty(carriers);
            Assert.Empty(scratch);
            Assert.Throws<ArgumentNullException>(() => GhostIconCarrier.Decide(null, -1, null, null, NewScratch()));
            Assert.Throws<ArgumentNullException>(() => GhostIconCarrier.Decide(null, -1, result, null, null));
        }

        // ---- the list filter ----

        [Fact]
        public void IsListHidden_EveryVisibilityButShown()
        {
            Assert.False(GhostIconCarrier.IsListHidden(GhostIconGroupVisibility.Shown));
            Assert.True(GhostIconCarrier.IsListHidden(GhostIconGroupVisibility.LoopHidden));
            Assert.True(GhostIconCarrier.IsListHidden(GhostIconGroupVisibility.CarrierHidden));
        }

        [Fact]
        public void RemoveListHidden_DropsOnlyTheNamedRows()
        {
            var rows = new List<uint> { 1, 2, 3, 4, 5 };
            int removed = GhostIconCarrier.RemoveListHidden(rows, pid => pid == 2 || pid == 4);
            Assert.Equal(2, removed);
            Assert.Equal(new uint[] { 1, 3, 5 }, rows);
            Assert.Equal(0, GhostIconCarrier.RemoveListHidden<uint>(null, pid => true));
            Assert.Equal(0, GhostIconCarrier.RemoveListHidden(rows, null));
        }

        [Fact]
        public void ListHiddenRecord_OnlyAHiddenFrameWithAStepTenReason()
        {
            var hidden = GhostIconPlacementPass.BuildHiddenRecord(7u, 10, 100.0, GhostIconGroupVisibility.LoopHidden);
            Assert.True(GhostIconPlacement.IsListHiddenRecord(hidden));
            Assert.True(GhostIconPlacement.IsListHiddenRecord(
                GhostIconPlacementPass.BuildHiddenRecord(7u, 10, 100.0, GhostIconGroupVisibility.CarrierHidden)));
            // Hidden before a non-looped recording starts keeps its row (step 10 does not move it).
            var beforeStart = hidden;
            beforeStart.Visibility = GhostIconGroupVisibility.Shown;
            Assert.False(GhostIconPlacement.IsListHiddenRecord(beforeStart));
            var placed = hidden;
            placed.Mode = GhostIconMode.Placed;
            Assert.False(GhostIconPlacement.IsListHiddenRecord(placed));
        }

        [Fact]
        public void IsListHidden_ReadsTheLatestRecord()
        {
            Assert.False(GhostIconPlacement.IsListHidden(7u));
            GhostIconPlacement.Record(GhostIconPlacementPass.BuildHiddenRecord(7u, 10, 100.0, GhostIconGroupVisibility.CarrierHidden));
            Assert.True(GhostIconPlacement.IsListHidden(7u));
            GhostIconPlacement.Record(new GhostIconPlacement { Pid = 7u, Frame = 11, Mode = GhostIconMode.Conic });
            Assert.False(GhostIconPlacement.IsListHidden(7u));
            GhostIconPlacement.Record(GhostIconPlacementPass.BuildHiddenRecord(7u, 12, 100.0, GhostIconGroupVisibility.LoopHidden));
            GhostIconPlacement.Forget(7u);
            Assert.False(GhostIconPlacement.IsListHidden(7u));
        }

        [Fact]
        public void HiddenRecord_NamesItsReasonAndCarriesNoPose()
        {
            var loop = GhostIconPlacementPass.BuildHiddenRecord(7u, 10, 100.0, GhostIconGroupVisibility.LoopHidden);
            Assert.Equal(GhostIconMode.Hidden, loop.Mode);
            Assert.False(loop.Shown);
            Assert.False(loop.HasPose);
            Assert.Equal(GhostIconPlacementPass.HiddenBranchLoop, loop.Branch);
            Assert.Equal(GhostIconPoseKind.BeforeStart, loop.PoseKind);
            Assert.False(GhostIconPlacement.ShouldDrawPlainMarker(true, loop.Mode, legacyDecision: true));

            var carrier = GhostIconPlacementPass.BuildHiddenRecord(7u, 10, 100.0, GhostIconGroupVisibility.CarrierHidden);
            Assert.Equal(GhostIconPlacementPass.HiddenBranchCarrier, carrier.Branch);
            Assert.Equal(GhostIconPoseKind.None, carrier.PoseKind);
            Assert.True(GhostIconPlacement.IsLoggedChange(loop, carrier));
        }

        [Fact]
        public void LoggedChange_SeesAVisibilityChangeAlone()
        {
            var a = new GhostIconPlacement { Mode = GhostIconMode.Hidden, Branch = "x", Visibility = GhostIconGroupVisibility.LoopHidden };
            var b = a;
            b.Visibility = GhostIconGroupVisibility.CarrierHidden;
            Assert.True(GhostIconPlacement.IsLoggedChange(a, b));
            Assert.False(GhostIconPlacement.IsLoggedChange(a, a));
        }

        // ---- the hand-off ----

        [Fact]
        public void Handoff_FollowsTheCarrierOrClears()
        {
            Assert.Equal(GhostIconCarrier.HiddenHandoff.None, GhostIconCarrier.DecideHiddenHandoff(false, 5u, 4u));
            Assert.Equal(GhostIconCarrier.HiddenHandoff.ToCarrier, GhostIconCarrier.DecideHiddenHandoff(true, 5u, 4u));
            Assert.Equal(GhostIconCarrier.HiddenHandoff.Clear, GhostIconCarrier.DecideHiddenHandoff(true, 0u, 4u));
            Assert.Equal(GhostIconCarrier.HiddenHandoff.Clear, GhostIconCarrier.DecideHiddenHandoff(true, 4u, 4u));
        }

        // ---- the map filter counts ----

        [Theory]
        [InlineData(0, true, 0x0001)]
        [InlineData(1, true, 0x0004)]
        [InlineData(2, true, 0x0002)]
        [InlineData(3, true, 0x0008)]
        [InlineData(4, true, 0x1000)]
        [InlineData(5, true, 0x0010)]
        [InlineData(6, true, 0x0020)]
        [InlineData(7, true, 0x0040)]
        [InlineData(8, true, 0x0800)]
        [InlineData(9, true, 0x0080)]
        [InlineData(10, true, 0x0100)]
        [InlineData(11, true, 0x0200)]
        [InlineData(12, true, 0x0400)]
        [InlineData(13, true, 0x4000)]
        [InlineData(14, true, 0)]
        [InlineData(99, true, 0x0002)]
        [InlineData(7, false, 0x0002)]
        public void FilterBucket_MatchesStockCountVessels(int vesselType, bool known, int expected)
        {
            Assert.Equal(expected, GhostIconCarrier.ResolveFilterBucket(vesselType, known));
        }

        [Fact]
        public void FilterBucket_ValuesAreTheStockEnumMembers()
        {
            Assert.Equal((int)MapViewFiltering.VesselTypeFilter.Ships, GhostIconCarrier.ResolveFilterBucket((int)VesselType.Ship, true));
            Assert.Equal((int)MapViewFiltering.VesselTypeFilter.Probes, GhostIconCarrier.ResolveFilterBucket((int)VesselType.Probe, true));
            Assert.Equal((int)MapViewFiltering.VesselTypeFilter.Unknown, GhostIconCarrier.ResolveFilterBucket((int)VesselType.Ship, false));
            Assert.Equal((int)MapViewFiltering.VesselTypeFilter.Debris, GhostIconCarrier.ResolveFilterBucket((int)VesselType.Debris, true));
            Assert.Equal((int)MapViewFiltering.VesselTypeFilter.EVAs, GhostIconCarrier.ResolveFilterBucket((int)VesselType.EVA, true));
        }

        [Fact]
        public void SubtractHidden_FloorsAtZero()
        {
            Assert.Equal(3, GhostIconCarrier.SubtractHidden(5, 2));
            Assert.Equal(0, GhostIconCarrier.SubtractHidden(1, 2));
            Assert.Equal(4, GhostIconCarrier.SubtractHidden(4, 0));
            Assert.Equal(4, GhostIconCarrier.SubtractHidden(4, -1));
        }

        [Fact]
        public void TrackingListFilter_NullVesselIsNotHidden()
        {
            Assert.False(GhostListHiddenTrackingListPatch.IsListHiddenGhost(null));
        }
    }
}
