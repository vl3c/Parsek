using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using Parsek;
using Parsek.Reaim;
using Xunit;

namespace Parsek.Tests
{
    // The flight orbit cache is keyed by committed index and segment index, and a re-aimed loop
    // member gets a new heliocentric segment every window at the same index. A cached orbit must
    // only be reused while it was built from the segment it is asked for (todo
    // REAIM-STALE-ORBIT-CACHE-SEAM-JUMP: windows 1+ of the looped Eve 3 drew window 0's conic,
    // 11 to 26 million km off Kerbin and Eve at the seams).
    public class OrbitCacheElementsTests
    {
        private const double KerbinPeriod = 9203545.0, EvePeriod = 5657995.0;
        private const double SpanStart = 1000.0, SpanEnd = 5000.0;
        private const double RecordedDeparture = 2000.0, RecordedArrival = 5000.0, RecordedTof = 3000.0;

        private static OrbitSegment Helio(double sma, double lan, double epoch)
        {
            return new OrbitSegment
            {
                startUT = RecordedDeparture,
                endUT = RecordedArrival,
                bodyName = "Sun",
                semiMajorAxis = sma,
                eccentricity = 0.18,
                inclination = 2.1,
                longitudeOfAscendingNode = lan,
                argumentOfPeriapsis = 40.0,
                meanAnomalyAtEpoch = 0.5,
                epoch = epoch,
            };
        }

        [Fact]
        public void SameElements_AreCurrent()
        {
            var sources = new Dictionary<long, OrbitCacheElements>();
            OrbitSegment seg = Helio(1.15e10, 30.0, 2000.0);
            sources[4000002] = OrbitCacheElements.From(seg);
            Assert.True(OrbitCacheElements.IsCurrent(sources, 4000002, seg));
        }

        [Fact]
        public void MissingSource_IsNotCurrent()
        {
            var sources = new Dictionary<long, OrbitCacheElements>();
            Assert.False(OrbitCacheElements.IsCurrent(sources, 4000002, Helio(1.15e10, 30.0, 2000.0)));
            Assert.False(OrbitCacheElements.IsCurrent(null, 4000002, Helio(1.15e10, 30.0, 2000.0)));
        }

        [Theory]
        [InlineData("sma")]
        [InlineData("ecc")]
        [InlineData("inc")]
        [InlineData("lan")]
        [InlineData("argPe")]
        [InlineData("mEp")]
        [InlineData("epoch")]
        [InlineData("body")]
        public void AnyChangedElement_IsNotCurrent(string field)
        {
            OrbitSegment a = Helio(1.15e10, 30.0, 2000.0);
            OrbitSegment b = a;
            switch (field)
            {
                case "sma": b.semiMajorAxis += 1.0; break;
                case "ecc": b.eccentricity += 1e-6; break;
                case "inc": b.inclination += 1e-6; break;
                case "lan": b.longitudeOfAscendingNode += 1e-6; break;
                case "argPe": b.argumentOfPeriapsis += 1e-6; break;
                case "mEp": b.meanAnomalyAtEpoch += 1e-6; break;
                case "epoch": b.epoch += 1.0; break;
                case "body": b.bodyName = "Kerbin"; break;
            }
            var sources = new Dictionary<long, OrbitCacheElements> { [7] = OrbitCacheElements.From(a) };
            Assert.False(OrbitCacheElements.IsCurrent(sources, 7, b));
        }

        // The span times and the attitude of a segment do not change the conic, so they do not
        // invalidate the cached orbit.
        [Fact]
        public void SpanAndAttitudeOnly_StayCurrent()
        {
            OrbitSegment a = Helio(1.15e10, 30.0, 2000.0);
            OrbitSegment b = a;
            b.startUT += 10.0;
            b.endUT += 10.0;
            b.isPredicted = true;
            var sources = new Dictionary<long, OrbitCacheElements> { [7] = OrbitCacheElements.From(a) };
            Assert.True(OrbitCacheElements.IsCurrent(sources, 7, b));
        }

        // Two consecutive windows of the real resolver hand the same member the heliocentric leg at
        // the SAME segment index, so the flight cache key (index * 10000 + segIdx) collides; the
        // window-0 entry must not be current for window 1's segment.
        [Fact]
        public void ConsecutiveReaimWindows_ShareTheKey_ButNotTheCachedOrbit()
        {
            var schedule = ReaimWindowPlanner.Plan(
                KerbinPeriod, EvePeriod, RecordedDeparture, RecordedTof, SpanStart, SpanEnd, 100_000.0);
            Assert.True(schedule.Valid, schedule.Reason);
            var resolver = new ReaimPlaybackResolver();
            resolver.BuilderOverrideForTesting = (string memberId, IReadOnlyList<OrbitSegment> memberSegments,
                ReaimMissionPlan p, ReaimWindowPlanner.ReaimWindowSchedule s, long window, out double shift) =>
            {
                shift = 0.0;
                // Each window's transfer departs a cadence later from a planet that has moved on.
                return new List<OrbitSegment> { Helio(1.15e10 + window, 30.0 + 215.0 * window, 2000.0 + window) };
            };
            var plan = new ReaimMissionPlan
            {
                Supported = true,
                LaunchBody = "Kerbin",
                TargetBody = "Eve",
                CommonAncestor = "Sun",
                RecordedDepartureUT = RecordedDeparture,
                RecordedArrivalUT = RecordedArrival,
                RecordedTransferTofSeconds = RecordedTof,
            };
            // The recorded member's own heliocentric leg (what the resolver pre-checks for).
            var member = new List<OrbitSegment>
            {
                new OrbitSegment
                {
                    startUT = RecordedDeparture - 100.0,
                    endUT = RecordedArrival + 100.0,
                    bodyName = "Sun",
                    semiMajorAxis = 1.2e10,
                },
            };

            double ut0 = schedule.FirstDepartureUT + 10.0;
            Assert.True(resolver.TryResolveWindowSegments("eve3", member, plan, schedule,
                schedule.PhaseAnchorUT, SpanStart, SpanEnd, schedule.CadenceSeconds, ut0,
                out List<OrbitSegment> seg0, out long w0));
            Assert.True(resolver.TryResolveWindowSegments("eve3", member, plan, schedule,
                schedule.PhaseAnchorUT, SpanStart, SpanEnd, schedule.CadenceSeconds, ut0 + schedule.CadenceSeconds,
                out List<OrbitSegment> seg1, out long w1));
            Assert.Equal(w0 + 1, w1);
            Assert.Equal(seg0.Count, seg1.Count);

            const long memberIndex = 400;
            long key = memberIndex * 10000 + 0;
            var sources = new Dictionary<long, OrbitCacheElements> { [key] = OrbitCacheElements.From(seg0[0]) };
            Assert.True(OrbitCacheElements.IsCurrent(sources, key, seg0[0]));
            Assert.False(OrbitCacheElements.IsCurrent(sources, key, seg1[0]));
        }

        // Every playback Orbit the flight positioner builds goes through the one cache helper that
        // checks the source elements; a second construction or a direct cache write would reuse a
        // stale conic again.
        [Fact]
        public void Positioner_BuildsAndCachesOrbitsOnlyThroughTheCheckedHelper()
        {
            string sourceDir = Path.GetFullPath(Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "..", "Source", "Parsek"));
            string text = StripLineComments(ParsekFlightGhostPositionerSourceFiles.ReadAll(sourceDir));
            Assert.Equal(1, Regex.Matches(text, @"new Orbit\(").Count);
            Assert.Equal(1, Regex.Matches(text, @"lane\.orbitCache\[[^\]]+\]\s*=").Count);
            Assert.Equal(1, Regex.Matches(text, @"lane\.orbitCacheSources\[[^\]]+\]\s*=").Count);
            Assert.Contains("OrbitCacheElements.IsCurrent(lane.orbitCacheSources, cacheKey, segment)", text);
            // The cache and its elements are dropped together, by the lane (P2b-10).
            Assert.Contains("lane.ClearOrbitCache();", text);
            string lane = StripLineComments(SourceTextCache.ReadAllText(
                Path.Combine(sourceDir, "Controllers", "ParsekFlightPlaybackLane.cs")));
            Assert.Matches(@"void ClearOrbitCache\(\)\s*\{\s*orbitCache\?\.Clear\(\);\s*orbitCacheSources\?\.Clear\(\);\s*\}", lane);
        }

        // A resolve-only reader shares the engine's orbit cache key, so it must resolve the
        // trajectory the engine plays (a re-aim member's window transfer), never the raw
        // committed recording: with the cache now checked per source segment, the two would
        // otherwise rebuild each other's conic every tick and the far watch drone would follow
        // the recorded transfer, millions of km from the drawn ghost.
        [Fact]
        public void SelectPlaybackTrajectory_PrefersTheEnginesEntryForTheSameRecording()
        {
            var rec = new Recording { RecordingId = "rec-400" };
            var reaimed = new Recording { RecordingId = "rec-400" };
            var other = new Recording { RecordingId = "rec-401" };
            Assert.Same(reaimed, ParsekFlightPlaybackHost.SelectPlaybackTrajectory(reaimed, rec));
            Assert.Same(rec, ParsekFlightPlaybackHost.SelectPlaybackTrajectory(other, rec));
            Assert.Same(rec, ParsekFlightPlaybackHost.SelectPlaybackTrajectory(null, rec));
            Assert.Same(reaimed, ParsekFlightPlaybackHost.SelectPlaybackTrajectory(reaimed, null));
        }

        [Theory]
        [InlineData("Controllers/FarWatchController.Gaps.cs", 3)]
        [InlineData("Controllers/ParsekFlightPlaybackHost.cs", 1)]
        public void ResolveOnlyReaders_ResolveTheEnginesTrajectory(string file, int expectedCalls)
        {
            string path = Path.GetFullPath(Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "..", "Source", "Parsek", file));
            string text = StripLineComments(SourceTextCache.ReadAllText(path));
            MatchCollection calls = Regex.Matches(text, @"Positioner\.TryResolvePlaybackWorldPosition\(([^;]*)\)");
            Assert.Equal(expectedCalls, calls.Count);
            foreach (Match call in calls)
            {
                string[] args = call.Groups[1].Value.Split(new[] { ',' }, 3);
                Assert.True(args.Length == 3 && args[1].Contains("PlaybackTrajectoryFor"),
                    file + ": " + call.Value);
            }
        }

        private static string StripLineComments(string source)
            => SourceScanText.StripCSharpComments(source);
    }
}
