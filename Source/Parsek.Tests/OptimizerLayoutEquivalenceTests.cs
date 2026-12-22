using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The optimizer reads no layout (design-recorder-format-step.md 4.6, 10.2, owner ruling R8):
    /// every committed fixture save runs through the optimization pass three times, once with
    /// every recording at layout 1 and twice with a mixed assignment (every second committed
    /// recording at 2, then the reverse), and the rows must come out the same: count, start / end
    /// UT, segment phase and role, split rule version, chain shape and index, and the Mission
    /// Profile of every tree. Run under the rules each save carries and with every recording at
    /// split rule version 3 (the burn cuts and the version-2 graze rules), so merges, splits and
    /// burn cuts all act. A merge of a v1 and a v2 piece must happen somewhere, or the cell
    /// could not see a layout comparison added to the merge decision.
    /// </summary>
    [Collection("Sequential")]
    public class OptimizerLayoutEquivalenceTests : IDisposable
    {
        private readonly List<string> liftLines = new List<string>();

        public OptimizerLayoutEquivalenceTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line =>
            {
                if (line.Contains("layout lifted"))
                    liftLines.Add(line);
            };
            RecordingStore.SuppressLogging = true;
            OptimizerRepeatPassSweepTests.Reset();
        }

        public void Dispose()
        {
            OptimizerRepeatPassSweepTests.Reset();
            RecordingStore.SuppressLogging = false;
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private enum Assignment { AllOne, OddTwo, EvenTwo }

        // The committed fixtures were optimized when they were committed, so they hold no merge
        // candidate of their own. One mergeable chain pair (two consecutive coast pieces of one
        // chain) is appended to every fixture run; it sits at two adjacent committed indices, so
        // each mixed assignment gives it one v1 and one v2 piece.
        private static void AddMergePair()
        {
            var tree = new RecordingTree
            {
                Id = "layout-eq-pair-tree",
                TreeName = "Layout pair",
                RootRecordingId = "layout-eq-head",
            };
            Recording head = PairSegment("layout-eq-head", 0, 17000, 17030);
            Recording tip = PairSegment("layout-eq-tip", 1, 17030, 17060);
            tree.AddOrReplaceRecording(head);
            tree.AddOrReplaceRecording(tip);
            RecordingStore.AddCommittedTreeForTesting(tree);
            RecordingStore.AddRecordingWithTreeForTesting(head);
            RecordingStore.AddRecordingWithTreeForTesting(tip);
        }

        private static Recording PairSegment(string id, int chainIndex, double startUT, double endUT)
        {
            var rec = new Recording
            {
                RecordingId = id,
                TreeId = "layout-eq-pair-tree",
                VesselName = "Layout pair",
                ChainId = "layout-eq-chain",
                ChainIndex = chainIndex,
                ChainBranch = 0,
                SegmentPhase = "exo",
                SegmentBodyName = "Mun",
                PlaybackEnabled = true,
                LoopIntervalSeconds = LoopTiming.UntouchedLoopIntervalSentinel,
            };
            rec.Points.Add(new TrajectoryPoint { ut = startUT, altitude = 50000, bodyName = "Mun" });
            rec.Points.Add(new TrajectoryPoint { ut = endUT, altitude = 50000, bodyName = "Mun" });
            return rec;
        }

        private static string Canonical(IReadOnlyList<Recording> recordings)
        {
            var ordered = recordings
                .OrderBy(r => r.TreeId, StringComparer.Ordinal)
                .ThenBy(r => r.StartUT)
                .ThenBy(r => r.EndUT)
                .ToList();
            // A split mints fresh recording and chain ids, so a chain is named by the position of
            // its first member in this order, never by its id.
            var chainNames = new Dictionary<string, string>(StringComparer.Ordinal);
            for (int i = 0; i < ordered.Count; i++)
            {
                string chain = ordered[i].ChainId;
                if (!string.IsNullOrEmpty(chain) && !chainNames.ContainsKey(chain))
                    chainNames[chain] = "c" + i.ToString(CultureInfo.InvariantCulture);
            }
            return string.Join("\n", ordered.Select(r => string.Join("|",
                r.TreeId,
                r.StartUT.ToString("R", CultureInfo.InvariantCulture),
                r.EndUT.ToString("R", CultureInfo.InvariantCulture),
                r.SegmentPhase, r.SegmentRole,
                r.SplitRuleVersion.ToString(CultureInfo.InvariantCulture),
                string.IsNullOrEmpty(r.ChainId) ? "-" : chainNames[r.ChainId],
                r.ChainIndex.ToString(CultureInfo.InvariantCulture),
                r.ChainBranch.ToString(CultureInfo.InvariantCulture),
                (r.TrackSections?.Count ?? 0).ToString(CultureInfo.InvariantCulture),
                (r.Points?.Count ?? 0).ToString(CultureInfo.InvariantCulture))));
        }

        private static string Profiles()
        {
            var parts = new List<string>();
            foreach (RecordingTree tree in RecordingStore.CommittedTrees.OrderBy(t => t.Id, StringComparer.Ordinal))
            {
                MissionProfile profile = MissionProfileBuilder.BuildProfile(new MissionProfileRequest
                {
                    Tree = tree,
                    BodyFacts = RecordingOptimizer.StockBodyFacts,
                    DateFormatter = ut => "UT " + ut.ToString("R", CultureInfo.InvariantCulture),
                });
                parts.Add(tree.Id + ":" + string.Join(";", profile.Rows.Select(r => string.Join("|",
                    r.Kind, r.Depth.ToString(CultureInfo.InvariantCulture),
                    r.UT.ToString("R", CultureInfo.InvariantCulture),
                    r.PhaseKind, r.PhaseClass, r.EventKind, r.BurnKind,
                    r.Time, r.Element, r.Location, r.Duration, r.Spent, r.Left, r.Result))));
            }
            return string.Join("\n", parts);
        }

        private static (string rows, string profiles) RunOne(string saveDir, int forcedVersion, Assignment assignment)
        {
            OptimizerRepeatPassSweepTests.Reset();
            OptimizerRepeatPassSweepTests.LoadFixture(saveDir);
            AddMergePair();
            List<Recording> committed = RecordingStore.CommittedRecordings.ToList();
            if (forcedVersion > 0)
                RecordingOptimizer.ForceSplitRuleVersionForTesting(committed, forcedVersion);
            for (int i = 0; i < committed.Count; i++)
            {
                int layout = 1;
                if (assignment == Assignment.OddTwo && i % 2 == 1) layout = 2;
                if (assignment == Assignment.EvenTwo && i % 2 == 0) layout = 2;
                committed[i].RecordingFormatVersion = layout;
            }
            CommittedListOptimizer.RunOptimizationPass();
            return (Canonical(RecordingStore.CommittedRecordings), Profiles());
        }

        private void Sweep(int forcedVersion, out int fixtures, out List<string> differing)
        {
            fixtures = 0;
            differing = new List<string>();
            foreach (string saveDir in OptimizerRepeatPassSweepTests.FixtureSaveDirs())
            {
                OptimizerRepeatPassSweepTests.Reset();
                if (OptimizerRepeatPassSweepTests.LoadFixture(saveDir) == 0)
                    continue;
                fixtures++;
                var baseline = RunOne(saveDir, forcedVersion, Assignment.AllOne);
                foreach (Assignment mixed in new[] { Assignment.OddTwo, Assignment.EvenTwo })
                {
                    var run = RunOne(saveDir, forcedVersion, mixed);
                    if (run.rows != baseline.rows)
                        differing.Add(Path.GetFileName(saveDir) + " rows (" + mixed + ")");
                    if (run.profiles != baseline.profiles)
                        differing.Add(Path.GetFileName(saveDir) + " profile (" + mixed + ")");
                }
            }
        }

        // catches (mutation 6): any layout comparison added to the merge decision, which would
        // leave a mixed v1 / v2 chain as two rows where the all-v1 save shows one.
        [Theory]
        [InlineData(0)]
        [InlineData(3)]
        public void EveryFixtureSave_MixedLayouts_GiveTheSameRowsAndProfiles(int forcedVersion)
        {
            Sweep(forcedVersion, out int fixtures, out List<string> differing);
            Assert.True(fixtures >= 50, $"the sweep must cover the fixture inventory (covered {fixtures})");
            Assert.True(differing.Count == 0,
                $"{differing.Count} run(s) differ from the all-v1 run: {string.Join(", ", differing)}");
            Assert.True(liftLines.Count > 0,
                "no merge of a v1 and a v2 piece happened, so the cell proves nothing about the merge decision");
        }
    }
}
