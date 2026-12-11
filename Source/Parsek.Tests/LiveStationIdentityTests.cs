using System;
using System.Collections.Generic;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>A live vessel as the tests hand it to <see cref="LiveStationIdentity"/>.</summary>
    internal struct TestLiveVessel
    {
        internal uint Pid;
        internal Guid? Guid;
        /// <summary>A ghost map ProtoVessel or the camera drone: never a candidate.</summary>
        internal bool Ghost;

        internal static TestLiveVessel Of(uint pid, string guid, bool ghost = false)
            => new TestLiveVessel { Pid = pid, Guid = guid == null ? (Guid?)null : new Guid(guid), Ghost = ghost };
    }

    /// <summary>The test live set: a list of vessels, ghosts skipped as the production set does.</summary>
    internal struct TestLiveVesselSet : ILiveVesselSet
    {
        internal List<TestLiveVessel> Vessels;

        public int Count => Vessels == null ? 0 : Vessels.Count;

        public bool TryGet(int index, out uint pid, out Guid? launchGuid)
        {
            TestLiveVessel v = Vessels[index];
            pid = v.Pid;
            launchGuid = v.Guid;
            return !v.Ghost;
        }

        internal static LiveStationMatch Resolve(LiveStationIdentity station, List<TestLiveVessel> vessels,
            out int index, out bool otherLaunch)
        {
            var set = new TestLiveVesselSet { Vessels = vessels };
            return station.Resolve(ref set, out index, out otherLaunch);
        }
    }

    // Looped station dock (todo LOOPED-DOCK-LIVE-STATION): the one rule that finds the live
    // vessel which IS the recorded station, shared by the step 3 live lock and the step 5 live
    // approach. The fixture's shape: bdock-relative-recorded recorded the station as pid
    // 3620499050 guid 97813bb6..., and after BDOCK-1's dock and undock the live station is pid
    // 3221171894 guid 85ee72cc..., joined only by an UndockReturn link row 85ee72cc -> 97813bb6.
    [Collection("Sequential")]
    public class LiveStationIdentityTests : IDisposable
    {
        internal const uint RecordedPid = 3620499050u;
        internal const string RecordedGuid = "97813bb6fd9b462288d98258fcff0bbd";
        internal const uint LivePid = 3221171894u;
        internal const string LiveGuid = "85ee72ccb9e04e6cb39113fd6f1b5bac";
        private const string OtherGuid = "0123456789abcdef0123456789abcdef";

        private readonly List<string> logLines = new List<string>();

        public LiveStationIdentityTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            VesselNameStore.ResetForTesting();
            VesselNameStore.EnsureLaunchIdentityLinkRuleInstalled();
        }

        public void Dispose()
        {
            VesselNameStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        /// <summary>The fixture's VESSEL_NAMES link row (kind UndockReturn).</summary>
        internal static void AddFixtureUndockLink()
        {
            VesselNameStore.EnsureLaunchIdentityLinkRuleInstalled();
            Assert.True(VesselNameStore.AddLink(LiveGuid, RecordedGuid, VesselIdentityLinkKind.UndockReturn, "test"));
        }

        private static LiveStationIdentity Station(uint pid = RecordedPid, string guid = RecordedGuid)
            => new LiveStationIdentity(pid, guid, "TestStation", "test");

        [Fact]
        public void Guid_MatchesOnANewPid()
        {
            var vessels = new List<TestLiveVessel> { TestLiveVessel.Of(LivePid, RecordedGuid) };
            Assert.Equal(LiveStationMatch.Guid,
                TestLiveVesselSet.Resolve(Station(), vessels, out int index, out bool other));
            Assert.Equal(0, index);
            Assert.False(other);
            Assert.Contains(logLines, l => l.Contains("[TestStation]") && l.Contains("rule=Guid")
                && l.Contains("recordedPid=3620499050") && l.Contains("livePid=3221171894")
                && l.Contains("liveGuid=" + RecordedGuid));
        }

        [Fact]
        public void Link_TheFixturesUndockReturn_NewPidAndGuid()
        {
            AddFixtureUndockLink();
            var vessels = new List<TestLiveVessel>
            {
                TestLiveVessel.Of(111u, OtherGuid),
                TestLiveVessel.Of(LivePid, LiveGuid),
            };
            Assert.Equal(LiveStationMatch.Link,
                TestLiveVesselSet.Resolve(Station(), vessels, out int index, out bool other));
            Assert.Equal(1, index);
            Assert.False(other);
            Assert.Contains(logLines, l => l.Contains("rule=Link") && l.Contains("recordedPid=3620499050")
                && l.Contains("recordedGuid=" + RecordedGuid) && l.Contains("livePid=3221171894")
                && l.Contains("liveGuid=" + LiveGuid));
        }

        [Fact]
        public void Link_MirrorDirection_RecordedGuidContinuesTheLiveOne()
        {
            // A station recorded under a re-keyed guid while the live vessel carries the guid the
            // link points at: the same identity, either way round.
            AddFixtureUndockLink();
            var vessels = new List<TestLiveVessel> { TestLiveVessel.Of(RecordedPid, RecordedGuid) };
            Assert.Equal(LiveStationMatch.Link,
                TestLiveVesselSet.Resolve(Station(LivePid, LiveGuid), vessels, out _, out _));
        }

        [Fact]
        public void Link_SiblingsOfOneAncestorStayApart()
        {
            // Two guids that both continue a third are not each other.
            Assert.True(VesselNameStore.AddLink(LiveGuid, RecordedGuid, VesselIdentityLinkKind.UndockReturn, "test"));
            Assert.True(VesselNameStore.AddLink(OtherGuid, RecordedGuid, VesselIdentityLinkKind.Spawn, "test"));
            var vessels = new List<TestLiveVessel> { TestLiveVessel.Of(LivePid, OtherGuid) };
            Assert.Equal(LiveStationMatch.None,
                TestLiveVesselSet.Resolve(Station(LivePid, LiveGuid), vessels, out _, out bool other));
            Assert.True(other);
        }

        [Fact]
        public void NoLink_TheFixturesLiveStationIsNotTheRecordedOne()
        {
            var vessels = new List<TestLiveVessel> { TestLiveVessel.Of(LivePid, LiveGuid) };
            Assert.Equal(LiveStationMatch.None,
                TestLiveVesselSet.Resolve(Station(), vessels, out int index, out bool other));
            Assert.Equal(-1, index);
            Assert.False(other);
            Assert.Contains(logLines, l => l.Contains("rule=None") && l.Contains("no live vessel is it"));
        }

        [Fact]
        public void Pid_WithAConclusivelyDifferentGuidAndNoLink_IsGone()
        {
            var vessels = new List<TestLiveVessel> { TestLiveVessel.Of(RecordedPid, OtherGuid) };
            Assert.Equal(LiveStationMatch.None,
                TestLiveVesselSet.Resolve(Station(), vessels, out int index, out bool other));
            Assert.Equal(-1, index);
            Assert.True(other);
            Assert.Contains(logLines, l => l.Contains("rule=None") && l.Contains("held by another launch"));
        }

        [Fact]
        public void Pid_WithAnUnknownGuidOnEitherSide_Matches()
        {
            var unknownLive = new List<TestLiveVessel> { TestLiveVessel.Of(RecordedPid, null) };
            Assert.Equal(LiveStationMatch.Pid, TestLiveVesselSet.Resolve(Station(), unknownLive, out _, out _));
            var knownLive = new List<TestLiveVessel> { TestLiveVessel.Of(RecordedPid, OtherGuid) };
            Assert.Equal(LiveStationMatch.Pid, TestLiveVesselSet.Resolve(Station(guid: null), knownLive, out _, out _));
            Assert.Equal(LiveStationMatch.Pid, TestLiveVesselSet.Resolve(Station(guid: "  "), knownLive, out _, out _));
            // An empty guid is unknown.
            var emptyLive = new List<TestLiveVessel>
            {
                new TestLiveVessel { Pid = RecordedPid, Guid = Guid.Empty },
            };
            Assert.Equal(LiveStationMatch.Pid, TestLiveVesselSet.Resolve(Station(), emptyLive, out _, out _));
            // No pid and no guid: nothing to find.
            Assert.Equal(LiveStationMatch.None,
                TestLiveVesselSet.Resolve(Station(0u, null), new List<TestLiveVessel> { TestLiveVessel.Of(0u, null) }, out _, out _));
        }

        [Fact]
        public void GhostMapVessel_NeverMatches()
        {
            AddFixtureUndockLink();
            var vessels = new List<TestLiveVessel>
            {
                TestLiveVessel.Of(RecordedPid, RecordedGuid, ghost: true),
                TestLiveVessel.Of(LivePid, LiveGuid, ghost: true),
            };
            Assert.Equal(LiveStationMatch.None,
                TestLiveVesselSet.Resolve(Station(), vessels, out int index, out bool other));
            Assert.Equal(-1, index);
            Assert.False(other);
        }

        [Fact]
        public void TwoCandidates_GuidOverLinkOverPid()
        {
            AddFixtureUndockLink();
            var pidOnly = TestLiveVessel.Of(RecordedPid, null);
            var linked = TestLiveVessel.Of(LivePid, LiveGuid);
            var exact = TestLiveVessel.Of(42u, RecordedGuid);

            var all = new List<TestLiveVessel> { pidOnly, linked, exact };
            Assert.Equal(LiveStationMatch.Guid, TestLiveVesselSet.Resolve(Station(), all, out int i1, out _));
            Assert.Equal(2, i1);

            var noExact = new List<TestLiveVessel> { pidOnly, linked };
            Assert.Equal(LiveStationMatch.Link, TestLiveVesselSet.Resolve(Station(), noExact, out int i2, out _));
            Assert.Equal(1, i2);

            var pidLast = new List<TestLiveVessel> { linked, pidOnly };
            Assert.Equal(LiveStationMatch.Link, TestLiveVesselSet.Resolve(Station(), pidLast, out int i3, out _));
            Assert.Equal(0, i3);

            var onlyPid = new List<TestLiveVessel> { pidOnly };
            Assert.Equal(LiveStationMatch.Pid, TestLiveVesselSet.Resolve(Station(), onlyPid, out int i4, out _));
            Assert.Equal(0, i4);
        }

        [Fact]
        public void Log_OncePerChange()
        {
            AddFixtureUndockLink();
            LiveStationIdentity station = Station();
            var vessels = new List<TestLiveVessel> { TestLiveVessel.Of(LivePid, LiveGuid) };
            for (int i = 0; i < 5; i++)
                TestLiveVesselSet.Resolve(station, vessels, out _, out _);
            Assert.Equal(1, logLines.FindAll(l => l.Contains("Live station identity:")).Count);

            vessels.Clear();
            TestLiveVesselSet.Resolve(station, vessels, out _, out _);
            TestLiveVesselSet.Resolve(station, vessels, out _, out _);
            Assert.Equal(2, logLines.FindAll(l => l.Contains("Live station identity:")).Count);
            Assert.Contains(logLines, l => l.Contains("rule=None"));
        }

        [Fact]
        public void LinkVerdict_FollowsTheLinkRowsVersion()
        {
            LiveStationIdentity station = Station();
            var vessels = new List<TestLiveVessel> { TestLiveVessel.Of(LivePid, LiveGuid) };
            Assert.Equal(LiveStationMatch.None, TestLiveVesselSet.Resolve(station, vessels, out _, out _));
            // The row arrives later (the undock happens while the identity is cached).
            AddFixtureUndockLink();
            Assert.Equal(LiveStationMatch.Link, TestLiveVesselSet.Resolve(station, vessels, out _, out _));
        }

        [Fact]
        public void For_KeepsOneIdentityPerPidAndGuid()
        {
            var cache = new List<LiveStationIdentity>();
            LiveStationIdentity a = LiveStationIdentity.For(cache, RecordedPid, RecordedGuid, 2, "T", "s");
            Assert.Same(a, LiveStationIdentity.For(cache, RecordedPid, RecordedGuid, 2, "T", "s"));
            LiveStationIdentity b = LiveStationIdentity.For(cache, RecordedPid, null, 2, "T", "s");
            Assert.NotSame(a, b);
            Assert.Equal(2, cache.Count);
            LiveStationIdentity c = LiveStationIdentity.For(cache, LivePid, LiveGuid, 2, "T", "s");
            Assert.Single(cache);
            Assert.Same(c, cache[0]);
        }

        // --- Step 3: the classification reads the station the resolver found ---

        [Fact]
        public void Classify_ALinkedLiveStation_IsNotGone()
        {
            OrbitSegment e = StationMeetingDiagnosticTests.StationElements();
            StationMeetingPoint meeting = StationOrbitMatchMeeting(e);
            StationLiveOrbit live = StationMeetingDiagnosticTests.LiveStation(e, LiveGuid);

            StationOrbitMatchResult gone = StationOrbitMatch.Classify(meeting, RecordedGuid, live);
            Assert.Equal(StationOrbitClass.Gone, gone.Class);

            AddFixtureUndockLink();
            StationOrbitMatchResult match = StationOrbitMatch.Classify(meeting, RecordedGuid, live);
            Assert.Equal(StationOrbitClass.Match, match.Class);
        }

        private static StationMeetingPoint StationOrbitMatchMeeting(OrbitSegment e)
        {
            Assert.True(BallisticExtrapolator.TwoBodyOrbit.TryCreateFromSegmentStoredFrame(
                e, StationMeetingPointTests.KerbinMu, out BallisticExtrapolator.TwoBodyOrbit o));
            return new StationMeetingPoint { BodyName = "Kerbin", UT = 150.0, Inertial = o.GetPositionAtUT(150.0) };
        }
    }
}
