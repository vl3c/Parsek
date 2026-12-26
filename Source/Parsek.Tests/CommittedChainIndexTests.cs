using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Todo PLAYBACK-FLAGS-CHAIN-QUERIES-QUADRATIC: <see cref="CommittedChainIndex"/> answers the
    /// committed-list chain queries from one walk of the list. Every cell here compares each
    /// indexed answer with the walk it replaces (<c>RecordingChainQueries.*Walk</c>,
    /// <see cref="LinkedOldTip.Is(Recording, IReadOnlyList{Recording})"/>) over the same list:
    /// named shapes (loops, mid-segments, dock / undock branches, linked old tips, gaps, duplicate
    /// indices, out-of-order lists, the empty list) and thousands of seeded random lists. The end
    /// UT is compared bit for bit (NaN and signed zero included). The scope cells pin that the
    /// public queries answer from the index only inside a scope over the list it was built from.
    /// </summary>
    [Collection("Sequential")]
    public class CommittedChainIndexTests : IDisposable
    {
        private static readonly MethodInfo AllocatedBytesMethod = typeof(GC).GetMethod(
            "GetAllocatedBytesForCurrentThread",
            BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);

        private static readonly Func<long> AllocatedBytes = AllocatedBytesMethod == null
            ? null
            : (Func<long>)Delegate.CreateDelegate(typeof(Func<long>), AllocatedBytesMethod);

        private readonly List<string> logLines = new List<string>();

        public CommittedChainIndexTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            RecordingStore.ResetForTesting();
            CommittedChainIndexScope.ResetForTesting();
        }

        public void Dispose()
        {
            CommittedChainIndexScope.ResetForTesting();
            RecordingStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static Recording Rec(string chainId, int index, int branch = 0, double endUT = 100.0,
            bool loop = false, int splitRuleVersion = 0)
        {
            return new Recording
            {
                RecordingId = Guid.NewGuid().ToString("N"),
                ChainId = chainId,
                ChainIndex = index,
                ChainBranch = branch,
                LoopPlayback = loop,
                SplitRuleVersion = splitRuleVersion,
                ExplicitEndUT = endUT,
            };
        }

        /// <summary>Asserts every indexed answer equals its walk for each probe over
        /// <paramref name="rows"/>; returns the number of comparisons made.</summary>
        private static int AssertSameAnswers(IReadOnlyList<Recording> rows, IEnumerable<Recording> extraProbes,
            IEnumerable<string> chainIdProbes, string context)
        {
            var index = new CommittedChainIndex();
            index.Build(rows);
            return AssertSameAnswers(index, rows, extraProbes, chainIdProbes, context);
        }

        private static int AssertSameAnswers(CommittedChainIndex index, IReadOnlyList<Recording> rows,
            IEnumerable<Recording> extraProbes, IEnumerable<string> chainIdProbes, string context)
        {
            int compared = 0;
            var probes = new List<Recording>(rows);
            if (extraProbes != null)
                probes.AddRange(extraProbes);
            for (int p = 0; p < probes.Count; p++)
            {
                Recording rec = probes[p];
                string where = context + " probe " + p.ToString(CultureInfo.InvariantCulture) + " ("
                    + Describe(rec) + ")";
                Assert.True(RecordingChainQueries.IsChainMidSegmentWalk(rec, rows) == index.IsChainMidSegment(rec),
                    "IsChainMidSegment differs: " + where);
                double walkEnd = RecordingChainQueries.GetChainEndUTWalk(rec, rows);
                double indexEnd = index.GetChainEndUT(rec);
                Assert.True(BitConverter.DoubleToInt64Bits(walkEnd) == BitConverter.DoubleToInt64Bits(indexEnd),
                    "GetChainEndUT differs: walk=" + walkEnd.ToString("R", CultureInfo.InvariantCulture)
                    + " index=" + indexEnd.ToString("R", CultureInfo.InvariantCulture) + " " + where);
                Assert.True(RecordingChainQueries.GetChainPredecessorIndexWalk(rec, rows) == index.GetChainPredecessorIndex(rec),
                    "GetChainPredecessorIndex differs: walk="
                    + RecordingChainQueries.GetChainPredecessorIndexWalk(rec, rows).ToString(CultureInfo.InvariantCulture)
                    + " index=" + index.GetChainPredecessorIndex(rec).ToString(CultureInfo.InvariantCulture) + " " + where);
                Assert.True(LinkedOldTip.Is(rec, rows) == index.IsLinkedOldTip(rec),
                    "IsLinkedOldTip differs: " + where);
                Assert.True(RecordingChainQueries.IsChainLoopingWalk(rec.ChainId, rows) == index.IsChainLooping(rec.ChainId),
                    "IsChainLooping(rec.ChainId) differs: " + where);
                compared += 5;
            }
            if (chainIdProbes != null)
            {
                foreach (string chainId in chainIdProbes)
                {
                    Assert.True(RecordingChainQueries.IsChainLoopingWalk(chainId, rows) == index.IsChainLooping(chainId),
                        "IsChainLooping differs for '" + (chainId ?? "(null)") + "' " + context);
                    compared++;
                }
            }
            // The two queries whose walks accept a null recording.
            Assert.Equal(RecordingChainQueries.GetChainPredecessorIndexWalk(null, rows), index.GetChainPredecessorIndex(null));
            Assert.Equal(LinkedOldTip.Is(null, rows), index.IsLinkedOldTip(null));
            return compared + 2;
        }

        private static string Describe(Recording rec)
        {
            return "chain=" + (rec.ChainId == null ? "(null)" : "'" + rec.ChainId + "'")
                + " idx=" + rec.ChainIndex.ToString(CultureInfo.InvariantCulture)
                + " branch=" + rec.ChainBranch.ToString(CultureInfo.InvariantCulture)
                + " loop=" + rec.LoopPlayback
                + " v=" + rec.SplitRuleVersion.ToString(CultureInfo.InvariantCulture)
                + " end=" + rec.EndUT.ToString("R", CultureInfo.InvariantCulture);
        }

        private static readonly string[] CommonChainIds = { null, "", "A", "B", "C", "missing" };

        // ---------------------------------------------------------------- named shapes

        [Fact]
        public void EmptyList_EveryQueryAnswersAsTheWalk()
        {
            var rows = new List<Recording>();
            var foreign = new[] { Rec("A", 0), Rec("A", 3), Rec(null, -1), Rec("A", 1, splitRuleVersion: 4) };
            int compared = AssertSameAnswers(rows, foreign, CommonChainIds, "empty");
            Assert.True(compared > 0);
            var index = new CommittedChainIndex();
            index.Build(null);
            Assert.False(index.IsChainMidSegment(Rec("A", 0)));
            Assert.Equal(-1, index.GetChainPredecessorIndex(Rec("A", 2)));
        }

        [Fact]
        public void StandaloneRecordingsOnly_NoChainFacts()
        {
            var rows = new List<Recording> { Rec(null, -1, endUT: 5), Rec("", -1, endUT: 6), Rec(null, 0, endUT: 7) };
            AssertSameAnswers(rows, null, CommonChainIds, "standalone");
            var index = new CommittedChainIndex();
            index.Build(rows);
            Assert.Equal(0, index.ChainBranchCount);
        }

        [Fact]
        public void LinearChain_HeadAndMiddleAreMidSegments_TipIsNot_EndIsTheTipsEnd()
        {
            Recording a0 = Rec("A", 0, endUT: 100), a1 = Rec("A", 1, endUT: 200), a2 = Rec("A", 2, endUT: 300);
            var rows = new List<Recording> { a0, a1, a2 };
            AssertSameAnswers(rows, null, CommonChainIds, "linear");

            var index = new CommittedChainIndex();
            index.Build(rows);
            Assert.True(index.IsChainMidSegment(a0));
            Assert.True(index.IsChainMidSegment(a1));
            Assert.False(index.IsChainMidSegment(a2));
            Assert.Equal(300.0, index.GetChainEndUT(a0));
            Assert.Equal(-1, index.GetChainPredecessorIndex(a0));
            Assert.Equal(0, index.GetChainPredecessorIndex(a1));
            Assert.Equal(1, index.GetChainPredecessorIndex(a2));
        }

        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(2)]
        public void LoopedPhaseAnywhereOnBranchZero_ChainLoops(int loopedIndex)
        {
            var rows = new List<Recording>();
            for (int i = 0; i < 3; i++)
                rows.Add(Rec("L", i, loop: i == loopedIndex));
            rows.Add(Rec("M", 0, branch: 1, loop: true)); // a looping branch-1 piece does not loop its chain
            rows.Add(Rec("M", 0));
            AssertSameAnswers(rows, null, new[] { "L", "M", "N", null, "" }, "loop " + loopedIndex);

            var index = new CommittedChainIndex();
            index.Build(rows);
            Assert.True(index.IsChainLooping("L"));
            Assert.False(index.IsChainLooping("M"));
        }

        /// <summary>The dock / undock chain of DockUndockChainTests.DockUndockChain_FullScenario:
        /// branch 0 runs launch -> approach -> docked -> station, branch 1 is the undocked
        /// continuation, which ends later but never sets the chain's end.</summary>
        [Fact]
        public void DockUndockChain_BranchesAndEnds()
        {
            Recording launch = Rec("D", 0, endUT: 100);
            Recording approach = Rec("D", 1, endUT: 200);
            Recording docked = Rec("D", 2, endUT: 300);
            Recording station = Rec("D", 3, endUT: 400);
            Recording undocked = Rec("D", 3, branch: 1, endUT: 900);
            Recording undocked2 = Rec("D", 4, branch: 1, endUT: 950, splitRuleVersion: 4);
            Recording undockedTip = Rec("D", 5, branch: 1, endUT: 990, splitRuleVersion: 4);
            var rows = new List<Recording> { launch, approach, docked, undocked, station, undocked2, undockedTip };
            AssertSameAnswers(rows, null, new[] { "D" }, "dock-undock");

            var index = new CommittedChainIndex();
            index.Build(rows);
            Assert.Equal(400.0, index.GetChainEndUT(approach));
            Assert.Equal(900.0, index.GetChainEndUT(undocked)); // its own end is higher than branch 0's
            Assert.False(index.IsChainMidSegment(undocked));
            Assert.True(index.IsChainMidSegment(docked));
            Assert.True(index.IsLinkedOldTip(undocked2));
            Assert.False(index.IsLinkedOldTip(undockedTip));
            Assert.Equal(-1, index.GetChainPredecessorIndex(undocked2));
            Assert.Equal(2, index.GetChainPredecessorIndex(station));
        }

        [Fact]
        public void LinkedOldTips_OnlyVersionFourWithALaterPieceOnItsOwnBranch()
        {
            Recording v4Head = Rec("T", 0, splitRuleVersion: 4);
            Recording v4Tip = Rec("T", 1, splitRuleVersion: 4);
            Recording v3Head = Rec("U", 0, splitRuleVersion: 3);
            Recording v3Tip = Rec("U", 1, splitRuleVersion: 3);
            Recording v4OtherBranch = Rec("T", 0, branch: 2, splitRuleVersion: 4);
            Recording v4Unchained = Rec(null, 0, splitRuleVersion: 4);
            var rows = new List<Recording> { v4Tip, v3Tip, v4Head, v3Head, v4OtherBranch, v4Unchained };
            AssertSameAnswers(rows, null, null, "linked-old-tip");

            var index = new CommittedChainIndex();
            index.Build(rows);
            Assert.True(index.IsLinkedOldTip(v4Head));
            Assert.False(index.IsLinkedOldTip(v4Tip));
            Assert.False(index.IsLinkedOldTip(v3Head));
            Assert.False(index.IsLinkedOldTip(v4OtherBranch));
            Assert.False(index.IsLinkedOldTip(v4Unchained));
        }

        /// <summary>A row with an ending (Destroyed, a predicted crash) and a child branch point.</summary>
        private static Recording EndedRow(string childBp, uint pid, int splitRuleVersion = 4, bool terminal = true)
        {
            Recording r = Rec(null, 0, splitRuleVersion: splitRuleVersion);
            r.ChildBranchPointId = childBp;
            r.VesselPersistentId = pid;
            if (terminal)
            {
                r.TerminalStateValue = TerminalState.Destroyed;
                r.TerminalPredicted = true;
            }
            return r;
        }

        private static Recording ChildAt(string parentBp, uint pid, string switchSession = null)
        {
            Recording r = Rec(null, 0, splitRuleVersion: 4);
            r.ParentBranchPointId = parentBp;
            r.VesselPersistentId = pid;
            r.SwitchSegmentSessionId = switchSession;
            return r;
        }

        // PREDICTED-DROP-LOST-AT-COMMIT-SELF-SUPERSEDE review: a version-4 row whose ship a child of its
        // switch link flies on keeps its ending as commit evidence, like an old tip with a chain successor.
        // catches: the index and the walk disagreeing on the switch-link half, a staging child with
        // another pid, a row with no ending, or a version 1 to 3 row counted as a linked old tip.
        [Fact]
        public void LinkedOldTips_SwitchLinkHalf_ARowWhoseShipAChildFliesOn()
        {
            Recording samePid = EndedRow("bp-a", 7u);
            Recording samePidChild = ChildAt("bp-a", 7u);
            Recording repidded = EndedRow("bp-b", 8u);
            Recording switchChild = ChildAt("bp-b", 99u, switchSession: "sess-1");
            Recording staging = EndedRow("bp-c", 9u);
            Recording otherShip = ChildAt("bp-c", 10u);
            Recording noEnding = EndedRow("bp-d", 11u, terminal: false);
            Recording noEndingChild = ChildAt("bp-d", 11u);
            Recording v3 = EndedRow("bp-e", 12u, splitRuleVersion: 3);
            Recording v3Child = ChildAt("bp-e", 12u);
            Recording lonely = EndedRow("bp-f", 13u);
            var rows = new List<Recording>
            {
                samePidChild, samePid, switchChild, repidded, staging, otherShip, noEnding, noEndingChild,
                v3, v3Child, lonely,
            };
            AssertSameAnswers(rows, null, null, "switch-link-half");

            var index = new CommittedChainIndex();
            index.Build(rows);
            Assert.True(index.IsLinkedOldTip(samePid));
            Assert.True(LinkedOldTip.Is(samePid, rows));
            Assert.True(index.IsLinkedOldTip(repidded));
            Assert.False(index.IsLinkedOldTip(staging));
            Assert.False(index.IsLinkedOldTip(noEnding));
            Assert.False(index.IsLinkedOldTip(v3));
            Assert.False(index.IsLinkedOldTip(lonely));
            Assert.False(index.IsLinkedOldTip(samePidChild));

            // A rebuild over a list without the children answers from the new list.
            index.Build(new List<Recording> { samePid, repidded });
            Assert.False(index.IsLinkedOldTip(samePid));
            Assert.False(index.IsLinkedOldTip(repidded));
        }

        [Fact]
        public void LinkedOldTip_NullEntriesSkipped_AsTheListWalkDoes()
        {
            Recording head = Rec("N", 0, splitRuleVersion: 4), tip = Rec("N", 1, splitRuleVersion: 4);
            var rows = new List<Recording> { head, null, tip, null };
            var index = new CommittedChainIndex();
            index.Build(rows);
            foreach (Recording rec in new[] { head, tip, null })
                Assert.Equal(LinkedOldTip.Is(rec, rows), index.IsLinkedOldTip(rec));
            Assert.True(index.IsLinkedOldTip(head));
        }

        [Fact]
        public void GapsInTheIndices_PredecessorStepsOverTheHole()
        {
            Recording g0 = Rec("G", 0), g2 = Rec("G", 2), g5 = Rec("G", 5), g9 = Rec("G", 9);
            var rows = new List<Recording> { g5, g0, g9, g2 };
            var foreign = new[] { Rec("G", 1), Rec("G", 3), Rec("G", 6), Rec("G", 10), Rec("G", 100) };
            AssertSameAnswers(rows, foreign, new[] { "G" }, "gaps");

            var index = new CommittedChainIndex();
            index.Build(rows);
            Assert.Equal(3, index.GetChainPredecessorIndex(g5)); // g2 at position 3
            Assert.Equal(0, index.GetChainPredecessorIndex(g9)); // g5 at position 0
            Assert.Equal(1, index.GetChainPredecessorIndex(g2)); // g0 at position 1
            Assert.Equal(2, index.GetChainPredecessorIndex(foreign[4])); // g9
        }

        [Fact]
        public void DuplicateIndices_FirstListPositionWins()
        {
            Recording a = Rec("Q", 0), b = Rec("Q", 1), c = Rec("Q", 1), d = Rec("Q", 2), e = Rec("Q", 0);
            var rows = new List<Recording> { d, c, a, b, e };
            AssertSameAnswers(rows, null, new[] { "Q" }, "duplicates");

            var index = new CommittedChainIndex();
            index.Build(rows);
            Assert.Equal(1, index.GetChainPredecessorIndex(d)); // c comes before b
            Assert.Equal(2, index.GetChainPredecessorIndex(b)); // a comes before e
        }

        [Fact]
        public void NegativeIndices_AndTheNoneSentinelFallbackMatch()
        {
            Assert.Equal(RecordingChainQueries.NoPreviousChainIndex, CommittedChainIndex.NoPreviousChainIndexSentinel);
            // No non-negative piece below index 1: the walk then matches a piece whose index is
            // the "none" sentinel (int.MinValue), first in list order.
            Recording sentinelA = Rec("S", int.MinValue), sentinelB = Rec("S", int.MinValue);
            Recording minusOne = Rec("S", -1), one = Rec("S", 1), three = Rec("S", 3);
            var rows = new List<Recording> { minusOne, sentinelB, one, sentinelA, three };
            AssertSameAnswers(rows, new[] { Rec("S", 2), Rec("S", 0), Rec("S", -5) }, new[] { "S" }, "sentinel");

            var index = new CommittedChainIndex();
            index.Build(rows);
            Assert.Equal(1, index.GetChainPredecessorIndex(one));
            Assert.Equal(2, index.GetChainPredecessorIndex(three));

            var noSentinel = new List<Recording> { minusOne, one };
            AssertSameAnswers(noSentinel, null, null, "no-sentinel");
            index.Build(noSentinel);
            Assert.Equal(-1, index.GetChainPredecessorIndex(one));
        }

        [Fact]
        public void EqualChainIdsInDifferentStringInstances_AreOneChain()
        {
            string id1 = new string(new[] { 'c', 'h', 'x' });
            string id2 = new string(new[] { 'c', 'h', 'x' });
            Assert.False(ReferenceEquals(id1, id2));
            var rows = new List<Recording> { Rec(id1, 0, endUT: 10), Rec(id2, 1, endUT: 20, loop: true) };
            AssertSameAnswers(rows, null, new[] { "chx", "CHX" }, "string-instances");

            var index = new CommittedChainIndex();
            index.Build(rows);
            Assert.True(index.IsChainMidSegment(rows[0]));
            Assert.True(index.IsChainLooping(id1));
            Assert.False(index.IsChainLooping("CHX")); // ordinal, as the walk
        }

        [Fact]
        public void EndUT_NaNNeverTaken_SignedZeroAndInfinitiesKeepTheWalksBits()
        {
            var nanEnd = new Recording
            {
                ChainId = "E", ChainIndex = 0, ExplicitEndUT = double.NaN,
                Points = new List<TrajectoryPoint> { new TrajectoryPoint { ut = double.NaN } },
            };
            Assert.True(double.IsNaN(nanEnd.EndUT));
            var rows = new List<Recording>
            {
                Rec("E", 1, endUT: -0.0),
                Rec("E", 2, endUT: 0.0),
                nanEnd,
                Rec("E", 3, endUT: double.NegativeInfinity),
                Rec("F", 0, endUT: double.PositiveInfinity),
                Rec("F", 1, endUT: 5.0),
                Rec("Z", 0, endUT: -0.0),
                Rec("Z", 1, endUT: 0.0),
                Rec("Z", 2, endUT: -10.0),
            };
            var probes = new[] { Rec("E", 0, endUT: -1.0), Rec("Z", 0, endUT: -20.0), Rec("Z", 0, endUT: -0.0) };
            AssertSameAnswers(rows, probes.Concat(new[] { nanEnd }), null, "end-ut");

            var index = new CommittedChainIndex();
            index.Build(rows);
            Assert.True(double.IsNaN(index.GetChainEndUT(nanEnd))); // the walk starts from the asker's own NaN
            Assert.Equal(BitConverter.DoubleToInt64Bits(-0.0),
                BitConverter.DoubleToInt64Bits(index.GetChainEndUT(probes[1]))); // the first zero in list order
        }

        // ---------------------------------------------------------------- random lists

        private static Recording RandomRec(Random rng, string[] chainPool)
        {
            string chainId = chainPool[rng.Next(chainPool.Length)];
            if (chainId != null && chainId.Length > 0 && rng.Next(3) == 0)
                chainId = new string(chainId.ToCharArray()); // equal value, other instance
            int index;
            int roll = rng.Next(20);
            if (roll == 0) index = int.MinValue;
            else if (roll < 3) index = -1;
            else index = rng.Next(0, 8);
            int[] branches = { 0, 0, 0, 0, 1, 1, 2, -1 };
            int[] versions = { 0, 1, 3, 4, 4 };
            var rec = new Recording
            {
                RecordingId = rng.Next().ToString("x8", CultureInfo.InvariantCulture),
                ChainId = chainId,
                ChainIndex = index,
                ChainBranch = branches[rng.Next(branches.Length)],
                LoopPlayback = rng.Next(5) == 0,
                SplitRuleVersion = versions[rng.Next(versions.Length)],
            };
            int endKind = rng.Next(12);
            if (endKind == 0)
            {
                rec.Points = new List<TrajectoryPoint> { new TrajectoryPoint { ut = double.NaN } };
            }
            else if (endKind == 1)
            {
                rec.ExplicitEndUT = rng.Next(2) == 0 ? 0.0 : -0.0;
            }
            else if (endKind == 2)
            {
                rec.ExplicitEndUT = rng.Next(2) == 0 ? double.PositiveInfinity : double.NegativeInfinity;
            }
            else if (endKind == 3)
            {
                // ExplicitEndUT NaN and no points: EndUT reads 0.0
            }
            else
            {
                rec.ExplicitEndUT = rng.Next(-3, 12) * 100.0; // repeats on purpose
            }
            return rec;
        }

        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(3)]
        public void RandomLists_EveryIndexedAnswerIsTheWalks(int seedBlock)
        {
            string[] chainPool = { null, "", "A", "A", "B", "B", "C", "D" };
            int compared = 0;
            var index = new CommittedChainIndex(); // one instance, rebuilt: buffers are reused across lists
            for (int s = 0; s < 500; s++)
            {
                int seed = seedBlock * 1000 + s;
                var rng = new Random(seed);
                int count = rng.Next(0, 45);
                var rows = new List<Recording>(count);
                for (int i = 0; i < count; i++)
                    rows.Add(RandomRec(rng, chainPool));
                var foreign = new List<Recording>();
                for (int i = 0; i < 6; i++)
                    foreign.Add(RandomRec(rng, chainPool));
                index.Build(rows);
                compared += AssertSameAnswers(index, rows, foreign, new[] { "A", "B", "C", "D", "E", null, "" },
                    "seed " + seed.ToString(CultureInfo.InvariantCulture));
            }
            Assert.True(compared > 10000, "compared " + compared.ToString(CultureInfo.InvariantCulture));
        }

        /// <summary>A large chain-heavy list (the cost test's shape, plus noise) in list order,
        /// reversed and shuffled: the heapsort orders any input.</summary>
        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(2)]
        public void LargeChains_AnyListOrder_SameAnswers(int order)
        {
            var rows = new List<Recording>();
            for (int m = 0; m < 4; m++)
                for (int p = 0; p < 100; p++)
                    rows.Add(Rec("mission-" + m.ToString(CultureInfo.InvariantCulture), p,
                        endUT: 1000.0 * m + p, loop: m == 2 && p == 50, splitRuleVersion: 4));
            for (int u = 0; u < 30; u++)
                rows.Add(Rec("mission-1", u, branch: 1, endUT: 99999.0));
            if (order == 1)
                rows.Reverse();
            else if (order == 2)
            {
                var rng = new Random(77);
                rows = rows.OrderBy(_ => rng.Next()).ToList();
            }
            AssertSameAnswers(rows, new[] { Rec("mission-0", 1000), Rec("mission-9", 3) },
                new[] { "mission-0", "mission-2", "mission-9" }, "large order " + order.ToString(CultureInfo.InvariantCulture));
        }

        // ---------------------------------------------------------------- scope

        private static List<Recording> CommitChain(string chainId, int pieces)
        {
            var added = new List<Recording>();
            for (int p = 0; p < pieces; p++)
            {
                Recording rec = Rec(chainId, p, endUT: 100.0 * (p + 1), loop: p == 1, splitRuleVersion: 4);
                RecordingStore.AddCommittedInternal(rec);
                added.Add(rec);
            }
            return added;
        }

        [Fact]
        public void Scope_PublicQueriesAnswerFromTheIndex_SameAsOutside()
        {
            List<Recording> chain = CommitChain("scope", 4);
            Recording standalone = Rec(null, -1, endUT: 7.0);
            RecordingStore.AddCommittedInternal(standalone);
            var outside = chain.Concat(new[] { standalone }).Select(r => (
                mid: RecordingChainQueries.IsChainMidSegment(r),
                end: RecordingChainQueries.GetChainEndUT(r),
                pred: RecordingChainQueries.GetChainPredecessorIndex(r),
                tip: RecordingChainQueries.IsLinkedOldTip(r),
                loop: RecordingChainQueries.IsChainLooping(r.ChainId))).ToList();
            Assert.Equal(0, CommittedChainIndexScope.Lookups);

            CommittedChainIndexScope.Begin(RecordingStore.CommittedRecordings, RecordingStore.StateVersion);
            try
            {
                Assert.True(CommittedChainIndexScope.IsOpen);
                var inside = chain.Concat(new[] { standalone }).Select(r => (
                    mid: RecordingChainQueries.IsChainMidSegment(r),
                    end: RecordingChainQueries.GetChainEndUT(r),
                    pred: RecordingChainQueries.GetChainPredecessorIndex(r),
                    tip: RecordingChainQueries.IsLinkedOldTip(r),
                    loop: RecordingChainQueries.IsChainLooping(r.ChainId))).ToList();
                Assert.Equal(outside, inside);
                Assert.Equal(25, CommittedChainIndexScope.Lookups);
                Assert.Equal(0, CommittedChainIndexScope.Fallbacks);
            }
            finally
            {
                CommittedChainIndexScope.End();
            }
            Assert.False(CommittedChainIndexScope.IsOpen);
            Assert.Contains(logLines, l => l.Contains("[RecordingStore]")
                && l.Contains("Chain query index: rows=5 chainBranches=1 lookups=25 walkFallbacks=0"));
        }

        [Fact]
        public void Scope_AListChangeInsideTheScope_FallsBackToTheWalk()
        {
            List<Recording> chain = CommitChain("stale", 2);
            CommittedChainIndexScope.Begin(RecordingStore.CommittedRecordings, RecordingStore.StateVersion);
            try
            {
                Assert.False(RecordingChainQueries.IsChainMidSegment(chain[1]));
                Recording later = Rec("stale", 2);
                RecordingStore.AddCommittedInternal(later); // count and state version move
                Assert.True(RecordingChainQueries.IsChainMidSegment(chain[1]));
                Assert.Equal(1, RecordingChainQueries.GetChainPredecessorIndex(later));
                Assert.Equal(1, CommittedChainIndexScope.Lookups);
                Assert.Equal(2, CommittedChainIndexScope.Fallbacks);
            }
            finally
            {
                CommittedChainIndexScope.End();
            }
        }

        [Fact]
        public void Scope_AStateVersionBumpAtTheSameCount_FallsBackToTheWalk()
        {
            List<Recording> chain = CommitChain("bump", 2);
            CommittedChainIndexScope.Begin(RecordingStore.CommittedRecordings, RecordingStore.StateVersion);
            try
            {
                RecordingStore.BumpStateVersion();
                Assert.True(RecordingChainQueries.IsChainMidSegment(chain[0]));
                Assert.Equal(0, CommittedChainIndexScope.Lookups);
                Assert.Equal(1, CommittedChainIndexScope.Fallbacks);
            }
            finally
            {
                CommittedChainIndexScope.End();
            }
        }

        [Fact]
        public void Scope_OtherListOrNoScope_Walks_AndNestedScopesShareTheOutermostIndex()
        {
            List<Recording> chain = CommitChain("nest", 3);
            Assert.Null(CommittedChainIndexScope.ActiveFor(RecordingStore.CommittedRecordings, RecordingStore.StateVersion));

            CommittedChainIndexScope.Begin(RecordingStore.CommittedRecordings, RecordingStore.StateVersion);
            CommittedChainIndexScope.Begin(new List<Recording>(), RecordingStore.StateVersion); // nested: keeps the outer index
            try
            {
                Assert.NotNull(CommittedChainIndexScope.ActiveFor(RecordingStore.CommittedRecordings, RecordingStore.StateVersion));
                Assert.Null(CommittedChainIndexScope.ActiveFor(new List<Recording>(chain), RecordingStore.StateVersion));
                Assert.Null(CommittedChainIndexScope.ActiveFor(null, RecordingStore.StateVersion));
                Assert.True(RecordingChainQueries.IsChainMidSegment(chain[0]));
            }
            finally
            {
                CommittedChainIndexScope.End();
            }
            Assert.True(CommittedChainIndexScope.IsOpen);
            CommittedChainIndexScope.End();
            Assert.False(CommittedChainIndexScope.IsOpen);
            CommittedChainIndexScope.End(); // an unmatched close is ignored
            Assert.False(CommittedChainIndexScope.IsOpen);
            Assert.Null(CommittedChainIndexScope.ActiveFor(RecordingStore.CommittedRecordings, RecordingStore.StateVersion));
        }

        /// <summary>Todo FRAME-COST-MANY-RECORDINGS: one index built again and again over a list
        /// whose rows change in between answers as the walks after every change, though a build
        /// over unchanged rows takes the facts of the last one.</summary>
        [Fact]
        public void KeptFacts_AfterAnyChangeOfARow_AnswerAsTheWalks()
        {
            var rows = new List<Recording>();
            for (int m = 0; m < 6; m++)
                for (int p = 0; p < 5; p++)
                    rows.Add(Rec("m" + m.ToString(CultureInfo.InvariantCulture), p, endUT: 100 * m + p, splitRuleVersion: 4));
            rows.Add(EndedRow("bp-1", 7u));
            rows.Add(ChildAt("bp-1", 7u));
            rows.Add(ChildAt("bp-2", 8u, "switch-a"));
            rows.Add(EndedRow("bp-2", 9u));
            var probes = new[] { "m0", "m1", "m2", "m3", "m4", "m5", "new", null, "" };
            var index = new CommittedChainIndex();
            var changes = new List<KeyValuePair<string, Action>>();
            void Add(string name, Action change) => changes.Add(new KeyValuePair<string, Action>(name, change));
            Add("nothing", () => { });
            Add("end", () => rows[4].ExplicitEndUT = 9000.0);
            Add("end NaN", () => rows[4].ExplicitEndUT = double.NaN);
            Add("end by a point", () => rows[9].Points.Add(new TrajectoryPoint { ut = 12345.0 }));
            Add("loop", () => rows[6].LoopPlayback = true);
            Add("loop off", () => rows[6].LoopPlayback = false);
            Add("chain index", () => rows[10].ChainIndex = 60);
            Add("branch", () => rows[13].ChainBranch = rows[14].ChainBranch = 1);
            Add("another branch", () => rows[14].ChainBranch = 2);
            Add("chain id", () => rows[15].ChainId = "new");
            Add("chain id gone", () => rows[16].ChainId = null);
            Add("switch stamp gone", () => rows[32].SwitchSegmentSessionId = null);
            Add("child's pid", () => rows[31].VesselPersistentId = 9u);
            Add("child's branch point", () => rows[31].ParentBranchPointId = "bp-2");
            Add("child leaves", () => rows[31].ParentBranchPointId = null);
            Add("switch stamp", () => rows[32].SwitchSegmentSessionId = "switch-b");
            Add("two rows swapped", () => { Recording r = rows[20]; rows[20] = rows[23]; rows[23] = r; });
            Add("row replaced", () => rows[21] = Rec("m4", 21, endUT: 7777.0, splitRuleVersion: 4));
            Add("row removed", () => rows.RemoveAt(0));
            Add("row added", () => rows.Add(Rec("m5", 99, endUT: 1.0, splitRuleVersion: 4)));

            foreach (KeyValuePair<string, Action> change in changes)
            {
                change.Value();
                index.Build(rows);
                AssertSameAnswers(index, rows, null, probes, change.Key);
                index.Release();
                Assert.Null(index.BuiltFrom);
                index.Build(rows);
                AssertSameAnswers(index, rows, null, probes, change.Key + ", built again");
            }

            // Another list with as many rows of its own is another build, whatever chain the last
            // question of the build before was about.
            var other = rows.Select((r, i) => Rec("m0", i, endUT: i, splitRuleVersion: 4)).ToList();
            Assert.False(index.IsChainLooping(rows[0].ChainId));
            index.Build(other);
            Assert.Equal(RecordingChainQueries.GetChainEndUTWalk(rows[0], other), index.GetChainEndUT(rows[0]));
            index.Build(rows);
            Assert.False(index.IsChainLooping(rows[0].ChainId));
            index.Build(new List<Recording> { Rec("in its slot", 0, loop: true) });
            Assert.False(index.IsChainLooping(rows[0].ChainId));
            index.Build(other);
            AssertSameAnswers(index, other, null, probes, "another list");
            index.Build(null);
            Assert.False(index.IsChainLooping("m0"));
        }

        /// <summary>A rebuild over a list it has seen allocates nothing (mono's per-thread
        /// counter; the Windows .NET Framework host has none and the cell returns), whether the
        /// rows still read the same or one of them changed.</summary>
        [Fact]
        public void Rebuild_OfASteadyList_AllocatesNothing()
        {
            if (AllocatedBytes == null)
                return;
            var rows = new List<Recording>();
            for (int m = 0; m < 40; m++)
                for (int p = 0; p < 10; p++)
                    rows.Add(Rec("m" + m.ToString(CultureInfo.InvariantCulture), p, endUT: p, splitRuleVersion: 4));
            var index = new CommittedChainIndex();
            index.Build(rows);
            index.Build(rows);
            long before = AllocatedBytes();
            for (int i = 0; i < 20; i++)
            {
                if (i >= 10)
                    rows[i].ExplicitEndUT = 1000.0 + i;
                index.Build(rows);
                index.GetChainPredecessorIndex(rows[i]);
                index.GetChainEndUT(rows[i]);
                index.IsLinkedOldTip(rows[i]);
            }
            long after = AllocatedBytes();
            Assert.True(after - before < 16, "allocated " + (after - before).ToString(CultureInfo.InvariantCulture) + " bytes");
        }
    }
}
