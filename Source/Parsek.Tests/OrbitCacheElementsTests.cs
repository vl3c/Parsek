using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization;
using System.Text.RegularExpressions;
using Parsek;
using Parsek.Reaim;
using Xunit;

namespace Parsek.Tests
{
    // The flight orbit cache finds an orbit by its leg (committed index and segment index) and its elements: a
    // re-aimed loop member gets a new heliocentric segment every window at the same index. A cached orbit must
    // only be reused for the segment it was built from (todo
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
            var cache = new FlightOrbitCache();
            OrbitSegment seg = Helio(1.15e10, 30.0, 2000.0);
            Orbit orbit = BlankOrbit();
            Assert.Equal(1, cache.Add(4000002, seg, orbit));
            Assert.True(cache.TryGet(4000002, seg, out Orbit found));
            Assert.Same(orbit, found);
        }

        [Fact]
        public void NothingKept_IsNotCurrent()
        {
            var cache = new FlightOrbitCache();
            OrbitSegment seg = Helio(1.15e10, 30.0, 2000.0);
            Assert.False(cache.TryGet(4000002, seg, out _));
            cache.Add(4000003, seg, BlankOrbit());
            Assert.False(cache.TryGet(4000002, seg, out _));
            Assert.True(cache.Remove(4000003));
            Assert.False(cache.TryGet(4000003, seg, out _));
            cache.Add(4000002, seg, BlankOrbit());
            cache.Clear();
            Assert.False(cache.TryGet(4000002, seg, out _));
        }

        // Two launches of one row that are under way together stand on the same leg in the same frame, each on an
        // orbit of its own (todo LOOP-OLDER-LAUNCH-ON-NEWER-ORBIT).
        [Fact]
        public void LaunchesOnOneLeg_EachKeepTheirOwnOrbit()
        {
            var cache = new FlightOrbitCache();
            OrbitSegment older = Helio(2.6857e10, 30.0, 2000.0), newer = Helio(2.6625e10, 200.0, 2000.0);
            Orbit ofOlder = BlankOrbit(), ofNewer = BlankOrbit();
            cache.Add(4180029, older, ofOlder);
            Assert.Equal(2, cache.Add(4180029, newer, ofNewer));
            for (int frame = 0; frame < 3; frame++)
            {
                Assert.True(cache.TryGet(4180029, older, out Orbit first));
                Assert.True(cache.TryGet(4180029, newer, out Orbit second));
                Assert.Same(ofOlder, first);
                Assert.Same(ofNewer, second);
            }
        }

        [Fact]
        public void PastTheMostOfALeg_TheOneNotUsedForLongestGoes()
        {
            var cache = new FlightOrbitCache();
            for (int i = 0; i < FlightOrbitCache.KeptPerLeg; i++)
                Assert.Equal(i + 1, cache.Add(7, Helio(1e10 + i, 30.0, 2000.0), BlankOrbit()));
            Assert.True(cache.TryGet(7, Helio(1e10, 30.0, 2000.0), out _));
            Assert.Equal(FlightOrbitCache.KeptPerLeg, cache.Add(7, Helio(2e10, 30.0, 2000.0), BlankOrbit()));
            Assert.False(cache.TryGet(7, Helio(1e10 + 1, 30.0, 2000.0), out _));
            for (int i = 0; i < FlightOrbitCache.KeptPerLeg; i++)
                Assert.Equal(i != 1, cache.TryGet(7, Helio(1e10 + i, 30.0, 2000.0), out _));
            Assert.True(cache.TryGet(7, Helio(2e10, 30.0, 2000.0), out _));
        }

        private static Orbit BlankOrbit() => (Orbit)FormatterServices.GetUninitializedObject(typeof(Orbit));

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
            Assert.False(OrbitCacheElements.From(a).Matches(b));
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
            Assert.True(OrbitCacheElements.From(a).Matches(b));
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
            var cache = new FlightOrbitCache();
            cache.Add(key, seg0[0], BlankOrbit());
            Assert.True(cache.TryGet(key, seg0[0], out _));
            Assert.False(cache.TryGet(key, seg1[0], out _));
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
            Assert.Equal(1, Regex.Matches(text, @"orbitCache\.Add\(").Count);
            Assert.Contains("lane.orbitCache.TryGet(cacheKey, segment, out orbit)", text);
            // The cache is dropped by the lane (P2b-10).
            Assert.Contains("lane.ClearOrbitCache();", text);
            string lane = StripLineComments(SourceTextCache.ReadAllText(
                Path.Combine(sourceDir, "Controllers", "ParsekFlightPlaybackLane.cs")));
            Assert.Matches(@"void ClearOrbitCache\(\)\s*\{\s*orbitCache\?\.Clear\(\);\s*\}", lane);
        }

        // The place a ghost is given again at the end of the frame is on the orbit it was placed on, which it holds.
        // Asked for by its leg, the older of two launches was drawn 80 million km away, on the newer one's orbit.
        [Fact]
        public void LateReapply_ReadsTheOrbitTheGhostWasPlacedOn()
        {
            string sourceDir = Path.GetFullPath(Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "..", "Source", "Parsek"));
            string placed = StripLineComments(ParsekFlightGhostPositionerSourceFiles.ReadAll(sourceDir));
            Assert.Equal(2, Regex.Matches(placed, @"\borbitCacheKey = ").Count);
            Assert.Equal(2, Regex.Matches(placed, @"\borbitCacheKey = (?:cacheKey,\s+orbit = orbit|cp\.CacheKey,\s+orbit = cp\.Orbit),").Count);
            string host = StripLineComments(SourceTextCache.ReadAllText(
                Path.Combine(sourceDir, "Controllers", "ParsekFlightPlaybackHost.cs")));
            Assert.Equal(2, Regex.Matches(host, @"Orbit orbit = e\.orbit;").Count);
            Assert.DoesNotMatch(@"orbitCache\??\.TryGet", host);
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
