using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Threading;
using Xunit;

namespace Parsek.Tests
{
    // The playback lane's resets: each clears exactly its own members, and a reset of one lane leaves
    // every member of another lane alone (two engines in one scene use the same recording indices).
    [Collection("Sequential")]
    public class ParsekFlightPlaybackLaneTests : IDisposable
    {
        internal static readonly string[] OrbitMembers =
        {
            nameof(ParsekFlightPlaybackLane.orbitCache),
        };

        internal static readonly string[] IndexKeyedMembers = OrbitMembers.Concat(new[]
        {
            nameof(ParsekFlightPlaybackLane.loggedOrbitSegments),
            nameof(ParsekFlightPlaybackLane.loggedOrbitRotationSegments),
        }).ToArray();

        internal static readonly string[] TeardownMembers = IndexKeyedMembers.Concat(new[]
        {
            nameof(ParsekFlightPlaybackLane.loggedRelativeStart),
            nameof(ParsekFlightPlaybackLane.loggedRecordedRelativeStart),
            nameof(ParsekFlightPlaybackLane.loggedRelativeBodyFixedPrimaryStart),
            nameof(ParsekFlightPlaybackLane.loggedAnchorNotFound),
            nameof(ParsekFlightPlaybackLane.unknownFrameTagWarned),
        }).ToArray();

        // What no reset touches.
        private static readonly string[] KeptMembers =
        {
            nameof(ParsekFlightPlaybackLane.Watch),
            nameof(ParsekFlightPlaybackLane.GhostWorlds),
            nameof(ParsekFlightPlaybackLane.Catalog),
            nameof(ParsekFlightPlaybackLane.GroundLift),
            nameof(ParsekFlightPlaybackLane.cachedLoopUnits),
            nameof(ParsekFlightPlaybackLane.LoopTurnBackBodiesOf),
            nameof(ParsekFlightPlaybackLane.AttitudeSeams),
            nameof(ParsekFlightPlaybackLane.ghostPosEntries),
            // Emptied by the first entry added to an empty ghostPosEntries.
            "ghostsWithPosEntry",
            nameof(ParsekFlightPlaybackLane.ghostPreCullReapplyFrame),
            nameof(ParsekFlightPlaybackLane.ghostLateUpdateReapplyFrame),
        };

        private readonly List<string> logLines = new List<string>();
        private readonly ParsekFlightPlaybackLane own = new ParsekFlightPlaybackLane(null, null, null);
        private readonly ParsekFlightPlaybackLane other = new ParsekFlightPlaybackLane(null, null, null);

        public ParsekFlightPlaybackLaneTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            Fill(own);
            Fill(other);
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
        }

        /// <summary>One item in every collection of the lane, under the same keys for every lane,
        /// and its own value in every other member a frame writes.</summary>
        internal static void Fill(ParsekFlightPlaybackLane lane)
        {
            lane.orbitCache.Add(40000, default(OrbitSegment), null);
            lane.loggedOrbitSegments.Add(40000);
            lane.loggedOrbitRotationSegments.Add(40000);
            lane.loggedRelativeStart.Add(4);
            lane.loggedRecordedRelativeStart.Add("rec|anchor");
            lane.loggedRelativeBodyFixedPrimaryStart.Add("rec|0");
            lane.loggedAnchorNotFound.Add(4);
            lane.unknownFrameTagWarned.Add("rec|0");
            lane.ghostPosEntries.Add(new ParsekFlightPlaybackLane.GhostPosEntry { recordingId = "rec" });
            lane.ghostPreCullReapplyFrame = 7;
            lane.ghostLateUpdateReapplyFrame = 8;
            lane.cachedLoopUnits = Units();
        }

        private static GhostPlaybackLogic.LoopUnitSet Units()
        {
            var unit = new GhostPlaybackLogic.LoopUnit(4, new[] { 4 }, 100.0, 200.0, 100.0, 100.0);
            return new GhostPlaybackLogic.LoopUnitSet(
                new Dictionary<int, GhostPlaybackLogic.LoopUnit> { { 4, unit } },
                new Dictionary<int, int> { { 4, 4 } });
        }

        /// <summary>The named members are empty and every other member is as <see cref="Fill"/> left
        /// it.</summary>
        internal static void AssertCleared(ParsekFlightPlaybackLane lane, params string[] cleared)
        {
            foreach (string name in TeardownMembers)
            {
                object held = Field(name).GetValue(lane);
                int count = held is FlightOrbitCache orbits
                    ? (orbits.TryGet(40000, default(OrbitSegment), out _) ? 1 : 0)
                    : ((IEnumerable)held).Cast<object>().Count();
                Assert.True(count == (cleared.Contains(name) ? 0 : 1), name + " holds " + count);
            }
            Assert.Equal("rec", Assert.Single(lane.ghostPosEntries).recordingId);
            Assert.Equal(7, lane.ghostPreCullReapplyFrame);
            Assert.Equal(8, lane.ghostLateUpdateReapplyFrame);
            Assert.True(lane.cachedLoopUnits.IsMember(4));
        }

        private static FieldInfo Field(string name)
        {
            FieldInfo field = typeof(ParsekFlightPlaybackLane).GetField(
                name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            Assert.True(field != null, name);
            return field;
        }

        [Fact]
        public void ClearForTeardown_ClearsTheOrbitsAndEveryLogOnceSet_OfItsOwnLaneOnly()
        {
            own.ClearForTeardown("scene-teardown");

            AssertCleared(own, TeardownMembers);
            AssertCleared(other);
        }

        [Fact]
        public void ClearIndexKeyedState_ClearsTheOrbitsAndTheTwoOrbitSets_OfItsOwnLaneOnly()
        {
            own.ClearIndexKeyedState("committed-recording-removed", 3);

            AssertCleared(own, IndexKeyedMembers);
            AssertCleared(other);
        }

        [Fact]
        public void ClearOrbitCache_ClearsTheOrbits_OfItsOwnLaneOnly()
        {
            own.ClearOrbitCache();

            AssertCleared(own, OrbitMembers);
            AssertCleared(other);
            Assert.Empty(logLines);
        }

        // The per-frame writes the resets leave alone are per lane too.
        [Fact]
        public void FrameStateOfOneLane_LeavesTheOtherLanes()
        {
            own.ghostPosEntries.Clear();
            own.cachedLoopUnits = GhostPlaybackLogic.LoopUnitSet.Empty;
            own.ghostPreCullReapplyFrame = own.ghostLateUpdateReapplyFrame = -1;

            AssertCleared(other);
            Assert.NotSame(own.AttitudeSeams, other.AttitudeSeams);
        }

        // A member added to the lane is either in a reset or named as kept.
        [Fact]
        public void EveryMember_IsResetOrNamedAsKept()
        {
            IEnumerable<string> fields = typeof(ParsekFlightPlaybackLane)
                .GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
                .Select(f => f.Name);
            Assert.Equal(TeardownMembers.Concat(KeptMembers).OrderBy(n => n, StringComparer.Ordinal),
                fields.OrderBy(n => n, StringComparer.Ordinal));
        }

        [Fact]
        public void Resets_LogOneLineEach_InInvariantCulture()
        {
            CultureInfo saved = Thread.CurrentThread.CurrentCulture;
            try
            {
                var culture = (CultureInfo)CultureInfo.GetCultureInfo("de-DE").Clone();
                culture.NumberFormat.NegativeSign = "~";
                Thread.CurrentThread.CurrentCulture = culture;

                own.ClearIndexKeyedState("preview-stop", -1);
                own.ClearForTeardown("scene-teardown");
                own.ClearForTeardown(null);
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = saved;
            }

            Assert.Equal(3, logLines.Count);
            Assert.EndsWith("[Parsek][VERBOSE][Flight] Playback lane index keys cleared: "
                + "reason=preview-stop index=-1 logKeys=2", logLines[0]);
            Assert.EndsWith("[Parsek][VERBOSE][Flight] Playback lane cleared: "
                + "reason=scene-teardown logKeys=5", logLines[1]);
            Assert.EndsWith("reason=(none) logKeys=0", logLines[2]);
        }

        // A clear outside the lane names its members one by one, and misses the next one added.
        [Fact]
        public void NoSiteClearsALanesCollectionsItself()
        {
            string root = System.IO.Path.GetFullPath(System.IO.Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "..", "Source", "Parsek"));
            string source = FarWatchSource.Strip(ParsekFlightSourceFiles.ReadAll(root));
            var clears = new System.Text.RegularExpressions.Regex(
                @"\b[lL]ane\s*\??\.\s*(" + string.Join("|", TeardownMembers) + @")\s*\??\.\s*Clear\s*\(");
            Assert.DoesNotMatch(clears, source);
            Assert.Contains("Lane.ClearForTeardown(\"scene-teardown\");", source);
        }
    }
}
