using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Reflection;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests
{
    /// <summary>
    /// Todo PLAYBACK-FLAGS-STALL-UNTIMED: the owner's game froze for 23.7 s between two
    /// <c>[ChainWalker] Intermediate spawn suppressed</c> lines written by the flight playback flags
    /// pass (<c>ParsekFlightPlaybackHost.ComputePlaybackFlags</c>) over about 400 committed
    /// recordings. These cells time that pass headless over the chain-heavy shape the stall was
    /// seen in: every recording a piece of a mission whose vessel a ghost chain holds back, so
    /// every piece takes the chain-suppression branch, the chain queries walk the whole list, and
    /// the playhead sits past every end so the continuation hold resolves for each tip. They pin
    /// that the pass's own work is milliseconds, not seconds, at that size (the per-recording
    /// chain queries are linear, the pass quadratic at most), and that it allocates nothing there
    /// either, so it cannot start a garbage collection of its own: a 23 s stall between two of its
    /// lines is not the loop's computation. Allocation is read with the runtime's per-thread
    /// counter, which mono (CI) has and the Windows .NET Framework test host does not; there the
    /// allocation check is skipped, as in <see cref="PlaybackFlagsPassAllocationTests"/>.
    /// </summary>
    [Collection("Sequential")]
    public class PlaybackFlagsPassChainCostTests : IDisposable
    {
        private const double NowUT = 5000000.0;
        // Far above what the pass takes (a few ms on a desktop, tens on a loaded CI runner) and far
        // below a stall: a pass this slow would be a defect of the pass itself.
        private const double MedianBudgetMs = 250.0;

        private static readonly MethodInfo AllocatedBytesMethod = typeof(GC).GetMethod(
            "GetAllocatedBytesForCurrentThread",
            BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
        // Bound once as a delegate: a reflection Invoke would box every reading it returns.
        private static readonly Func<long> AllocatedBytes = AllocatedBytesMethod == null
            ? null
            : (Func<long>)Delegate.CreateDelegate(typeof(Func<long>), AllocatedBytesMethod);

        private delegate TrajectoryPlaybackFlags[] FlagsPass(
            IReadOnlyList<Recording> committed, double currentUT, ReFlySessionMarker marker);

        private readonly ITestOutputHelper output;
        private readonly List<string> logLines = new List<string>();
        private double logClock = 2048.0;

        public PlaybackFlagsPassChainCostTests(ITestOutputHelper output)
        {
            this.output = output;
            ParsekLog.ResetTestOverrides();
            int testThread = Environment.CurrentManagedThreadId;
            ParsekLog.TestSinkForTesting = line =>
            {
                if (Environment.CurrentManagedThreadId == testThread)
                    logLines.Add(line);
            };
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.ClockOverrideForTesting = () => logClock;
            FlightRecorder.FrameCountProviderForTesting = () => 321;
            RecordingStore.ResetForTesting();
            CommittedChainIndexScope.ResetForTesting();
            PlaybackScopeTracker.ResetForTesting();
            ReFlySettleStabilityTracker.Reset();
            RelativeAnchorResolver.ResetForTesting();
            RelativeAnchorResolver.FrameProviderForTesting = () => 9;
            GhostPlaybackLogic.ResetVesselCacheForTesting();
            GhostPlaybackLogic.SetVesselExistsOverrideForTesting(pid => false);
            GhostPlaybackLogic.SetLiveVesselsOverrideForTesting(Array.Empty<(uint, string)>);
            StockDebrisSettings.MaxPersistentDebrisForTesting = StockDebrisSettings.UnlimitedBudget;
        }

        public void Dispose()
        {
            ParsekScenario.SetInstanceForTesting(null);
            RecordingStore.ResetForTesting();
            CommittedChainIndexScope.ResetForTesting();
            PlaybackScopeTracker.ResetForTesting();
            ReFlySettleStabilityTracker.Reset();
            RelativeAnchorResolver.ResetForTesting();
            GhostPlaybackLogic.ResetVesselExistsOverride();
            StockDebrisSettings.MaxPersistentDebrisForTesting = null;
            GhostPlaybackLogic.ResetLiveVesselsOverrideForTesting();
            GhostPlaybackLogic.ResetVesselCacheForTesting();
            FlightRecorder.FrameCountProviderForTesting = null;
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static FlagsPass BindPass(ParsekFlight host)
        {
            MethodInfo method = typeof(ParsekFlightPlaybackHost).GetMethod(
                "ComputePlaybackFlags", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(method);
            return (FlagsPass)Delegate.CreateDelegate(typeof(FlagsPass), host.PlaybackHost, method);
        }

        /// <summary>
        /// <paramref name="missions"/> missions of <paramref name="pieces"/> chain pieces each, every
        /// piece of a mission the same vessel (pid and launch guid), orbiting at its end, with a
        /// vessel snapshot; one ghost chain per mission claims that vessel after every piece ends,
        /// so every piece is an intermediate link. The last piece of every other mission also has
        /// its terminal spawn superseded, so the continuation hold walks the list for it.
        /// </summary>
        private static Dictionary<uint, GhostChain> BuildChainHeavyCareer(int missions, int pieces)
        {
            ParsekScenario.SetInstanceForTesting(new ParsekScenario
            {
                RecordingSupersedes = new List<RecordingSupersedeRelation>(),
                RecordingRewindRetirements = new List<RecordingRewindRetirement>(),
            });
            var chains = new Dictionary<uint, GhostChain>();
            var ic = CultureInfo.InvariantCulture;
            for (int m = 0; m < missions; m++)
            {
                var tree = new RecordingTree
                {
                    Id = "tree-" + m.ToString(ic),
                    TreeName = "Mission " + m.ToString(ic),
                };
                uint pid = (uint)(200000 + m);
                string guid = m.ToString("x8", ic) + "0000111122223333444455556666";
                string chainId = "chain-" + tree.Id;
                double missionStart = 1000.0 + m * 20000.0;
                for (int p = 0; p < pieces; p++)
                {
                    var snapshot = new ConfigNode("VESSEL");
                    snapshot.AddValue("sit", "ORBITING");
                    snapshot.AddValue("pid", guid);
                    double start = missionStart + p * 1000.0;
                    var rec = new Recording
                    {
                        RecordingId = m.ToString("x4", ic) + p.ToString("x4", ic) + "aaaabbbbccccddddeeeeffff",
                        VesselName = "Mission " + m.ToString(ic) + " Ship",
                        VesselPersistentId = pid,
                        RecordedVesselGuid = guid,
                        VesselSnapshot = snapshot,
                        TreeId = tree.Id,
                        ChainId = chainId,
                        ChainIndex = p,
                        SplitRuleVersion = LinkedOldTip.SplitRuleVersion,
                        TerminalStateValue = TerminalState.Orbiting,
                        TerminalOrbitBody = "Kerbin",
                        TerminalOrbitSemiMajorAxis = 700000.0,
                        Points = new List<TrajectoryPoint>
                        {
                            new TrajectoryPoint { ut = start, bodyName = "Kerbin" },
                            new TrajectoryPoint { ut = start + 600.0, bodyName = "Kerbin" },
                        },
                    };
                    if (p == pieces - 1 && m % 2 == 0)
                        rec.TerminalSpawnSupersededByRecordingId = "later-" + rec.RecordingId;
                    tree.Recordings[rec.RecordingId] = rec;
                    RecordingStore.AddCommittedInternal(rec);
                }
                tree.RebuildBackgroundMap();
                RecordingStore.AddCommittedTreeForTesting(tree);

                var chain = new GhostChain
                {
                    OriginalVesselPid = pid,
                    LaunchGuid = guid,
                    GhostStartUT = missionStart,
                    SpawnUT = NowUT + 1000.0,
                    TipRecordingId = "claim-tip-" + m.ToString(ic),
                    TipTreeId = "claim-tree-" + m.ToString(ic),
                };
                chain.Links.Add(new ChainLink
                {
                    recordingId = "claim-tip-" + m.ToString(ic),
                    treeId = "claim-tree-" + m.ToString(ic),
                    ut = NowUT + 500.0,
                    interactionType = "MERGE",
                    recordedVesselGuid = guid,
                });
                chains[pid] = chain;
            }
            return chains;
        }

        /// <summary>
        /// The median pass time and the bytes allocated per pass. Allocation is read around each
        /// pass and summed over the passes that were not slow: a pass the timer measured over
        /// <see cref="PlaybackFlagsPassTimer.SlowPassThresholdMs"/> may write the slow-pass Warn,
        /// whose text is built from that pass's numbers, so its bytes are the diagnostic's and not
        /// the pass's work. That happens when the wall clock stops inside a pass (a busy CI machine
        /// preempting the test thread, a collection another test's allocations started), whatever
        /// the pass decided; the median budget bounds how often.
        /// </summary>
        private double MedianPassMs(ParsekFlight host, FlagsPass pass, int frames,
            out int intermediateLines, out long bytesPerPass, out int slowPasses)
        {
            // A pass before every piece puts the whole career in replay scope (a rewind to before
            // it), so no piece is dormant as unreplayed history and every spawn decision runs.
            pass(RecordingStore.CommittedRecordings, 1.0, null);
            double ut = NowUT;
            for (int f = 0; f < 5; f++)
                pass(RecordingStore.CommittedRecordings, ut += 0.02, null);
            var samples = new double[frames];
            long measuredBytes = 0;
            int measuredPasses = 0;
            slowPasses = 0;
            for (int f = 0; f < frames; f++)
            {
                long bytesBefore = AllocatedBytes == null ? 0 : AllocatedBytes();
                long t0 = Stopwatch.GetTimestamp();
                pass(RecordingStore.CommittedRecordings, ut += 0.02, null);
                samples[f] = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
                long bytesAfter = AllocatedBytes == null ? 0 : AllocatedBytes();
                if (PlaybackFlagsPassTimer.IsSlowPass(host.PlaybackHost.LastPlaybackFlagsPass.TotalMs))
                {
                    slowPasses++;
                    continue;
                }
                measuredBytes += bytesAfter - bytesBefore;
                measuredPasses++;
            }
            bytesPerPass = AllocatedBytes == null || measuredPasses == 0 ? -1 : measuredBytes / measuredPasses;
            intermediateLines = logLines.Count(l => l.Contains("Intermediate spawn suppressed"));
            Array.Sort(samples);
            return samples[samples.Length / 2];
        }

        [Theory]
        [InlineData(40, 10)]
        [InlineData(4, 100)]
        [InlineData(1, 400)]
        public void ChainHeavyCareer_FlagsPassIsMilliseconds(int missions, int pieces)
        {
            Dictionary<uint, GhostChain> chains = BuildChainHeavyCareer(missions, pieces);
            ParsekFlight host = FlightPlaybackExplainabilityTests.CreateFlightHostForPlaybackFlagTests();
            host.activeGhostChains = chains;
            FlagsPass pass = BindPass(host);

            double median = MedianPassMs(host, pass, 20, out int intermediateLines, out long bytesPerPass,
                out int slowPasses);
            TrajectoryPlaybackFlags[] flags = pass(RecordingStore.CommittedRecordings, NowUT + 1.0, null);

            output.WriteLine(string.Format(CultureInfo.InvariantCulture,
                "flags pass over {0} chain pieces ({1} missions x {2}) with {3} ghost chains: median {4:F2} ms, " +
                "{5} bytes per pass ({6} slow passes left out)",
                RecordingStore.CommittedRecordings.Count, missions, pieces, chains.Count, median, bytesPerPass, slowPasses));
            // Every piece took the chain-suppression branch (one rate-limited line each, clock held).
            Assert.Equal(missions * pieces, intermediateLines);
            Assert.All(flags, f => Assert.False(f.needsSpawn));
            // Todo PLAYBACK-FLAGS-CHAIN-QUERIES-QUADRATIC: every chain query of the pass answered from
            // the pass's one index, none by a walk of the committed list: looping, mid-segment, end
            // and linked old tip for every piece, the predecessor for every piece but a head, and the
            // spawn gate's mid-segment for every piece but the tips whose terminal spawn is
            // superseded (every other mission's), which the spawn decision refuses before it.
            int n = missions * pieces;
            int expectedLookups = 4 * n + (n - missions) + (n - (missions + 1) / 2);
            output.WriteLine(string.Format(CultureInfo.InvariantCulture,
                "chain index of the last pass: lookups={0} walkFallbacks={1}",
                CommittedChainIndexScope.Lookups, CommittedChainIndexScope.Fallbacks));
            Assert.False(CommittedChainIndexScope.IsOpen);
            Assert.Equal(0, CommittedChainIndexScope.Fallbacks);
            Assert.Equal(expectedLookups, CommittedChainIndexScope.Lookups);
            Assert.True(median < MedianBudgetMs, string.Format(CultureInfo.InvariantCulture,
                "the flags pass over {0} chain pieces took a median {1:F1} ms",
                missions * pieces, median));
            if (bytesPerPass >= 0)
                Assert.True(bytesPerPass < 16, string.Format(CultureInfo.InvariantCulture,
                    "the flags pass over {0} chain pieces allocated {1} bytes per pass", missions * pieces, bytesPerPass));
        }

        private static double MedianMs(int runs, Func<int> body)
        {
            var samples = new double[runs];
            int sink = 0;
            for (int r = 0; r < runs; r++)
            {
                long t0 = Stopwatch.GetTimestamp();
                sink += body();
                samples[r] = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
            }
            Assert.True(sink >= 0);
            Array.Sort(samples);
            return samples[runs / 2];
        }

        /// <summary>
        /// Todo PLAYBACK-FLAGS-CHAIN-QUERIES-QUADRATIC: the chain queries the pass asks for every
        /// piece (looping, mid-segment twice, end, linked old tip, predecessor: seven walks), once by
        /// walking the committed list per query as before, once from one index built per pass. Same
        /// answers (pinned in <see cref="CommittedChainIndexTests"/>); the index is the cheaper by
        /// far, since the walks are quadratic in chain pieces and the index linear.
        /// </summary>
        [Theory]
        [InlineData(40, 10)]
        [InlineData(4, 100)]
        [InlineData(1, 400)]
        public void ChainQueries_OneIndexPerPass_AgainstAWalkPerQuery(int missions, int pieces)
        {
            BuildChainHeavyCareer(missions, pieces);
            IReadOnlyList<Recording> rows = RecordingStore.CommittedRecordings;
            var index = new CommittedChainIndex();

            Func<int> walks = () =>
            {
                int hits = 0;
                for (int i = 0; i < rows.Count; i++)
                {
                    Recording rec = rows[i];
                    if (RecordingChainQueries.IsChainLoopingWalk(rec.ChainId, rows)) hits++;
                    if (RecordingChainQueries.IsChainMidSegmentWalk(rec, rows)) hits++;
                    if (RecordingChainQueries.IsChainMidSegmentWalk(rec, rows)) hits++;
                    if (RecordingChainQueries.GetChainEndUTWalk(rec, rows) > 0.0) hits++;
                    if (LinkedOldTip.Is(rec, rows)) hits++;
                    hits += RecordingChainQueries.GetChainPredecessorIndexWalk(rec, rows) >= 0 ? 1 : 0;
                }
                return hits;
            };
            Func<int> indexed = () =>
            {
                int hits = 0;
                index.Build(rows);
                for (int i = 0; i < rows.Count; i++)
                {
                    Recording rec = rows[i];
                    if (index.IsChainLooping(rec.ChainId)) hits++;
                    if (index.IsChainMidSegment(rec)) hits++;
                    if (index.IsChainMidSegment(rec)) hits++;
                    if (index.GetChainEndUT(rec) > 0.0) hits++;
                    if (index.IsLinkedOldTip(rec)) hits++;
                    hits += index.GetChainPredecessorIndex(rec) >= 0 ? 1 : 0;
                }
                return hits;
            };
            Assert.Equal(walks(), indexed());

            double walkMs = MedianMs(11, walks);
            double indexMs = MedianMs(11, indexed);
            output.WriteLine(string.Format(CultureInfo.InvariantCulture,
                "chain queries over {0} pieces ({1} x {2}): a walk per query {3:F3} ms, one index per pass {4:F3} ms",
                rows.Count, missions, pieces, walkMs, indexMs));
            Assert.True(indexMs * 4.0 < walkMs, string.Format(CultureInfo.InvariantCulture,
                "the index took {0:F3} ms against {1:F3} ms for the walks", indexMs, walkMs));
        }
    }
}
