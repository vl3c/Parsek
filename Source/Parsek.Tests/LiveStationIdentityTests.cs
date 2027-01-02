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
        /// <summary>The flightIDs of its parts.</summary>
        internal uint[] Parts;

        internal static TestLiveVessel Of(uint pid, string guid, bool ghost = false, uint[] parts = null)
            => new TestLiveVessel { Pid = pid, Guid = guid == null ? (Guid?)null : new Guid(guid), Ghost = ghost, Parts = parts };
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

        public bool Carries(int index, uint partFlightId)
            => Vessels[index].Parts != null && Array.IndexOf(Vessels[index].Parts, partFlightId) >= 0;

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
            VesselNameStore.EnsureLaunchIdentityLinkRuleInstalled();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        // catches: a station docked to a ship that kept its own id, never found; and a stranger taken for it.
        [Fact]
        public void DockedToAShipThatKeptItsId_FoundByItsRootPart_AndOnlyThen()
        {
            LiveStationIdentity station = Station();
            var vessels = new List<TestLiveVessel>
            {
                TestLiveVessel.Of(RecordedPid, OtherGuid, parts: new[] { 7u }), // another launch of the same craft
                TestLiveVessel.Of(5u, "11111111111111111111111111111111", ghost: true, parts: new[] { 40u }),
                TestLiveVessel.Of(6u, "22222222222222222222222222222222", parts: new[] { 30u, 40u }),
            };
            Assert.Equal(LiveStationMatch.None, TestLiveVesselSet.Resolve(station, vessels, out _, out bool other));
            Assert.True(other);
            VesselNameStore.RecordDockAbsorb(40u, RecordedGuid, "test");
            Assert.Equal(LiveStationMatch.Part, TestLiveVesselSet.Resolve(station, vessels, out int index, out other));
            Assert.Equal((2, 40u, false), (index, station.DockedRootPartUId, other));
            // The same launch looked up by another recorded guid of it, and one that is not it.
            AddFixtureUndockLink();
            Assert.Equal(LiveStationMatch.Part, TestLiveVesselSet.Resolve(Station(LivePid, LiveGuid), vessels, out index, out _));
            Assert.Equal(2, index);
            Assert.Equal(LiveStationMatch.None, TestLiveVesselSet.Resolve(Station(RecordedPid, "33333333333333333333333333333333"), vessels, out _, out _));
            Assert.Equal(LiveStationMatch.Pid, TestLiveVesselSet.Resolve(Station(guid: null), vessels, out _, out _));
            // A vessel that is the station itself comes first.
            vessels.Add(TestLiveVessel.Of(LivePid, LiveGuid));
            Assert.Equal(LiveStationMatch.Link, TestLiveVesselSet.Resolve(station, vessels, out index, out _));
            Assert.Equal((3, 0u), (index, station.DockedRootPartUId));
        }

        // catches: the station lost when the end of a flight puts the docked pair back with new part numbers.
        [Fact]
        public void ThePairPutBackWithNewPartNumbers_IsStillFound()
        {
            LiveStationIdentity station = Station();
            VesselNameStore.RecordDockAbsorb(40u, RecordedGuid, "test");
            var vessels = new List<TestLiveVessel> { TestLiveVessel.Of(6u, OtherGuid, parts: new[] { 140u }) };
            Assert.Equal(LiveStationMatch.None, TestLiveVesselSet.Resolve(station, vessels, out _, out _));
            VesselNameStore.CopyDockAbsorbsForUidMap(new Dictionary<uint, uint> { [40u] = 140u }, "test");
            Assert.Equal(LiveStationMatch.Part, TestLiveVesselSet.Resolve(station, vessels, out _, out _));
            Assert.Equal(140u, station.DockedRootPartUId);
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
            var cache = new LiveStationIdentityCache("T", "s");
            LiveStationIdentity a = cache.For(RecordedPid, RecordedGuid);
            Assert.Same(a, cache.For(RecordedPid, RecordedGuid));
            LiveStationIdentity b = cache.For(RecordedPid, null);
            Assert.NotSame(a, b);
            LiveStationIdentity c = cache.For(LivePid, LiveGuid);
            Assert.NotSame(a, c);
            Assert.NotSame(b, c);
            Assert.Same(c, cache.For(LivePid, LiveGuid));
            Assert.Same(b, cache.For(RecordedPid, null));
            Assert.Same(a, cache.For(RecordedPid, RecordedGuid));
            Assert.Equal(0, cache.Evictions);
        }

        private static string DistinctGuid(int i)
            => new Guid(i + 1, 0x5a5a, 0x1234, 1, 2, 3, 4, 5, 6, 7, 8).ToString("N");

        [Fact]
        public void For_MoreIdentitiesThanTheOldCap_SecondRoundLogsNothing()
        {
            // The per-frame loop signature probes every anchor of every looping mission and route
            // through one shared cache: 40 identities in rotation must keep their logged outcome.
            var cache = new LiveStationIdentityCache("TestStation", "test");
            var vessels = new List<TestLiveVessel>();
            for (int i = 0; i < 40; i += 2)
                vessels.Add(TestLiveVessel.Of(5000u + (uint)i, DistinctGuid(i)));
            for (int i = 0; i < 40; i++)
                TestLiveVesselSet.Resolve(cache.For(5000u + (uint)i, DistinctGuid(i)), vessels, out _, out _);
            Assert.Equal(40, logLines.FindAll(l => l.Contains("Live station identity:")).Count);

            logLines.Clear();
            for (int round = 0; round < 3; round++)
                for (int i = 0; i < 40; i++)
                    TestLiveVesselSet.Resolve(cache.For(5000u + (uint)i, DistinctGuid(i)), vessels, out _, out _);
            Assert.Empty(logLines.FindAll(l => l.Contains("Live station identity:")));
            Assert.Equal(0, cache.Evictions);
        }

        [Fact]
        public void For_PastItsCapacity_EvictsTheLeastRecentlyUsed_AndARecreatedIdentityLogsVerbose()
        {
            var cache = new LiveStationIdentityCache("TestStation", "test", capacity: 4);
            var vessels = new List<TestLiveVessel>();
            var made = new List<LiveStationIdentity>();
            for (int i = 0; i < 4; i++)
            {
                made.Add(cache.For(100u + (uint)i, null));
                TestLiveVesselSet.Resolve(made[i], vessels, out _, out _);
            }
            // Touch 102 and 103 so 100 and 101 are the least recently used.
            cache.For(102u, null);
            cache.For(103u, null);
            LiveStationIdentity fifth = cache.For(104u, null);
            Assert.Equal(2, cache.Evictions);
            Assert.Same(made[2], cache.For(102u, null));
            Assert.Same(made[3], cache.For(103u, null));
            Assert.Same(fifth, cache.For(104u, null));
            Assert.Contains(logLines, l => l.Contains("Live station identity cache: evicted 2 of 4"));

            logLines.Clear();
            LiveStationIdentity again = cache.For(100u, null);
            Assert.NotSame(made[0], again);
            TestLiveVesselSet.Resolve(again, vessels, out _, out _);
            Assert.DoesNotContain(logLines, l => l.Contains("[INFO]") && l.Contains("Live station identity:"));
            Assert.Contains(logLines, l => l.Contains("[VERBOSE]") && l.Contains("Live station identity: rule=None")
                && l.Contains("re-created after a cache eviction"));

            // A real change of that identity's outcome is Info again.
            vessels.Add(TestLiveVessel.Of(100u, null));
            TestLiveVesselSet.Resolve(again, vessels, out _, out _);
            Assert.Contains(logLines, l => l.Contains("[INFO]") && l.Contains("Live station identity: rule=Pid"));
        }

        [Fact]
        public void LinkRows_ReadOncePerVersion_AndNeverWithoutRows()
        {
            int linkRuleCalls = 0, joinedCalls = 0;
            Func<string, string, bool> linkRule = VesselLaunchIdentity.GuidLinkRule;
            Func<string, List<string>> joinedRule = VesselLaunchIdentity.JoinedGuidsRule;
            try
            {
                VesselLaunchIdentity.GuidLinkRule = (a, b) => { linkRuleCalls++; return linkRule(a, b); };
                VesselLaunchIdentity.JoinedGuidsRule = g => { joinedCalls++; return joinedRule(g); };

                var vessels = new List<TestLiveVessel>();
                for (int i = 0; i < 320; i++)
                    vessels.Add(TestLiveVessel.Of(7000u + (uint)i, DistinctGuid(i)));

                // No link rows: the link check is skipped entirely.
                LiveStationIdentity noRows = Station();
                for (int pass = 0; pass < 2; pass++)
                    Assert.Equal(LiveStationMatch.None, TestLiveVesselSet.Resolve(noRows, vessels, out _, out _));
                Assert.Equal(0, joinedCalls);
                Assert.Equal(0, linkRuleCalls);
                Assert.Equal(0, noRows.LinkedGuidBuildsForTesting);

                // With a row: the joined guids are read once, then every vessel is a Guid compare.
                // Straight to the store: AddFixtureUndockLink re-installs the real rules.
                Assert.True(VesselNameStore.AddLink(LiveGuid, RecordedGuid, VesselIdentityLinkKind.UndockReturn, "test"));
                vessels.Add(TestLiveVessel.Of(LivePid, LiveGuid));
                LiveStationIdentity station = Station();
                Assert.Equal(LiveStationMatch.Link, TestLiveVesselSet.Resolve(station, vessels, out int index, out _));
                Assert.Equal(320, index);
                Assert.Equal(1, joinedCalls);
                Assert.Equal(LiveStationMatch.Link, TestLiveVesselSet.Resolve(station, vessels, out _, out _));
                Assert.Equal(1, joinedCalls);
                Assert.Equal(0, linkRuleCalls);
                Assert.Equal(1, station.LinkedGuidBuildsForTesting);

                // The exact guid present: the links are not read at all.
                LiveStationIdentity exact = Station();
                vessels.Insert(0, TestLiveVessel.Of(RecordedPid, RecordedGuid));
                Assert.Equal(LiveStationMatch.Guid, TestLiveVesselSet.Resolve(exact, vessels, out _, out _));
                Assert.Equal(0, exact.LinkedGuidBuildsForTesting);
                Assert.Equal(1, joinedCalls);
            }
            finally
            {
                VesselLaunchIdentity.GuidLinkRule = linkRule;
                VesselLaunchIdentity.JoinedGuidsRule = joinedRule;
            }
        }

        [Fact]
        public void JoinedGuids_AreExactlyThePositivelySameIdentitySet()
        {
            string a = DistinctGuid(1), b = DistinctGuid(2), c = DistinctGuid(3), d = DistinctGuid(4);
            string e = DistinctGuid(5), x = DistinctGuid(6), y = DistinctGuid(7);
            // a -> b -> c, d -> b, e -> x, y -> y is refused; plus a cycle-free unrelated pair.
            Assert.True(VesselNameStore.AddLink(a, b, VesselIdentityLinkKind.Spawn, "test"));
            Assert.True(VesselNameStore.AddLink(b, c, VesselIdentityLinkKind.Resume, "test"));
            Assert.True(VesselNameStore.AddLink(d, b, VesselIdentityLinkKind.UndockReturn, "test"));
            Assert.True(VesselNameStore.AddLink(e, x, VesselIdentityLinkKind.Spawn, "test"));
            var universe = new[] { a, b, c, d, e, x, y };
            foreach (string recorded in universe)
            {
                var expected = new HashSet<string>();
                foreach (string g in universe)
                    if (g != recorded && VesselLaunchIdentity.GuidsPositivelySameIdentity(recorded, g))
                        expected.Add(g);
                var actual = new HashSet<string>(VesselNameStore.GuidsJoinedToIdentity(recorded) ?? new List<string>());
                Assert.True(expected.SetEquals(actual), "recorded=" + recorded);
            }
            // a and d both continue b: siblings stay apart.
            Assert.DoesNotContain(d, VesselNameStore.GuidsJoinedToIdentity(a));
        }

        [Fact]
        public void AllZeroRecordedGuid_IsUnknown_InTheResolverAndTheClassification()
        {
            // VesselLaunchIdentity reads the all-zero guid as unknown (ReadLaunchGuid,
            // GuidsPositivelySameIdentity): the resolver falls back to the pid, and the lock's
            // classification must not then call the vessel it found another launch.
            string zero = Guid.Empty.ToString();
            Assert.Null(VesselLaunchIdentity.KnownGuidOrNull(zero));
            Assert.Null(VesselLaunchIdentity.KnownGuidOrNull(Guid.Empty.ToString("N")));
            Assert.Equal(RecordedGuid, VesselLaunchIdentity.KnownGuidOrNull(RecordedGuid));

            var vessels = new List<TestLiveVessel> { TestLiveVessel.Of(RecordedPid, OtherGuid) };
            Assert.Equal(LiveStationMatch.Pid,
                TestLiveVesselSet.Resolve(Station(guid: zero), vessels, out _, out bool other));
            Assert.False(other);

            OrbitSegment e = StationMeetingDiagnosticTests.StationElements();
            StationMeetingPoint meeting = StationOrbitMatchMeeting(e);
            Assert.Equal(StationOrbitClass.Match,
                StationOrbitMatch.Classify(meeting, zero, StationMeetingDiagnosticTests.LiveStation(e, OtherGuid)).Class);
            // The mirror: an all-zero live guid against a known recorded guid.
            var zeroLive = new List<TestLiveVessel> { new TestLiveVessel { Pid = RecordedPid, Guid = Guid.Empty } };
            Assert.Equal(LiveStationMatch.Pid, TestLiveVesselSet.Resolve(Station(), zeroLive, out _, out _));
            Assert.Equal(StationOrbitClass.Match,
                StationOrbitMatch.Classify(meeting, RecordedGuid, StationMeetingDiagnosticTests.LiveStation(e, zero)).Class);
            // A known, different guid with no link stays Gone.
            Assert.Equal(StationOrbitClass.Gone,
                StationOrbitMatch.Classify(meeting, RecordedGuid, StationMeetingDiagnosticTests.LiveStation(e, OtherGuid)).Class);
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
