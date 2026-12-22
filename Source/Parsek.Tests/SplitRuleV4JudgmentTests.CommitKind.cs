using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Build step 4 of split rule version 4, what runs the later-flight append
    /// (docs/dev/design-split-rule-v4.md 5.4 reader audit, "TreeCommitService"): only a copy of
    /// a committed tree committed as a flight (<see cref="TreeCommitKind.Flight"/>), never the
    /// deep clone an ending rewrite commits (<see cref="TreeCommitKind.EndingRewrite"/>); the
    /// link writes the committed old tip only once the commit is certain to go through; and the
    /// source gates that pin the commit callers' kinds and the two playback wirings of a
    /// linked old tip. The ending-rewrite cells of the three rewrite callers live beside their
    /// version 1 to 3 twins (RecoveryOverridesPredictedCrashTests,
    /// PredictedTouchdownStockFateTests).
    /// </summary>
    public partial class SplitRuleV4JudgmentTests
    {
        // catches: the append run for an ending rewrite, a Re-Fly tree, the committed object
        // itself or another tree's copy.
        [Fact]
        public void ShouldRunLaterFlightAppend_OnlyAFlightCopyOutsideAReFlySession()
        {
            var committed = new RecordingTree { Id = "t1" };
            var copy = new RecordingTree { Id = "t1" };
            Assert.True(TreeCommitService.ShouldRunLaterFlightAppend(committed, copy, TreeCommitKind.Flight, null, out string r));
            Assert.Null(r);
            Assert.True(TreeCommitService.ShouldRunLaterFlightAppend(committed, copy, TreeCommitKind.Flight, "t-other", out _));
            Assert.False(TreeCommitService.ShouldRunLaterFlightAppend(committed, copy, TreeCommitKind.EndingRewrite, null, out r));
            Assert.Equal("ending-rewrite", r);
            Assert.False(TreeCommitService.ShouldRunLaterFlightAppend(committed, copy, TreeCommitKind.Flight, "t1", out r));
            Assert.Equal("re-fly-session", r);
            Assert.False(TreeCommitService.ShouldRunLaterFlightAppend(committed, committed, TreeCommitKind.Flight, null, out r));
            Assert.Equal("not-a-copy", r);
            Assert.False(TreeCommitService.ShouldRunLaterFlightAppend(committed, new RecordingTree { Id = "t2" },
                TreeCommitKind.Flight, null, out r));
            Assert.Equal("other-tree", r);
            Assert.False(TreeCommitService.ShouldRunLaterFlightAppend(committed, copy, (TreeCommitKind)7, null, out r));
            Assert.Equal("unknown-kind", r);
        }

        /// <summary>A one-row committed version-4 tree (no chain yet, a predicted tail past its
        /// last flown instant at 3000, crew end states resolved) and its live copy flown on past
        /// the commit end: the shape every link write changes.</summary>
        private RecordingTree CommitLinkShape(string treeId, string id, out Recording oldTip, out RecordingTree live)
        {
            Recording c1 = Build(id, 0, Lko(3000));
            Terminal(c1, 3000);
            c1.OrbitSegments.Add(new OrbitSegment
            {
                startUT = 3000, endUT = 5000, bodyName = "Kerbin", semiMajorAxis = 680000, eccentricity = 0.006,
                meanAnomalyAtEpoch = 1.0, epoch = 3000, isPredicted = true,
            });
            c1.GhostVisualSnapshot = CrewSnapshot("Jebediah Kerman");
            c1.VesselSnapshot = CrewSnapshot("Jebediah Kerman");
            var tree = new RecordingTree { Id = treeId, TreeName = treeId, RootRecordingId = id, ActiveRecordingId = id };
            tree.AddOrReplaceRecording(c1);
            CommitThroughTheRealPath(tree);
            CommittedListOptimizer.RunOptimizationPass();
            RecordingTree stored = Stored(treeId);
            oldTip = stored.Recordings[id];
            Assert.True(string.IsNullOrEmpty(oldTip.ChainId), "one row, no chain yet");
            KerbalsModule.PopulateCrewEndStates(oldTip, stored);
            Assert.NotNull(oldTip.CrewEndStates);

            live = LiveCopy(stored);
            Recording liveTip = live.Recordings[id];
            Assert.True(PredictedEndingTakeover.DropPredictedEndingForTakeover(liveTip, 3000, "v4 cell").Dropped);
            FlyOn(liveTip, Build(id + "-later", 3000, Burn(30), Rails(2000, "Kerbin", 900000, 0.05)));
            Terminal(liveTip, liveTip.EndUT);
            return stored;
        }

        // Design 5.4 reader audit (TreeCommitService), the genuine later flight: the same live
        // copy committed as a flight is appended after the old tip and the link is written; the
        // log names it. The kind is the only difference from the ending-rewrite twin below.
        // catches: the commit-kind gate refusing a flight (a later flight replacing an
        // organized row again, as under split rules 1 to 3).
        [Fact]
        public void CommitKind_Flight_ALiveCopyFlownOn_IsAppended_TheLinkWritten()
        {
            CommitLinkShape("tp-ckf", "ckf1", out Recording oldTip, out RecordingTree live);
            Assert.True(TreeCommitService.CommitTree(live, TreeCommitKind.Flight));
            RecordingTree after = Stored("tp-ckf");
            Assert.Same(oldTip, after.Recordings["ckf1"]);
            Assert.Equal(2, after.Recordings.Count);
            Assert.False(string.IsNullOrEmpty(oldTip.ChainId), "the link chained the old tip");
            Assert.Equal(3000, oldTip.EndUT, 3);
            Assert.Null(oldTip.CrewEndStates);
            Assert.Contains(logLines, l => l.Contains("split rules v4 append: later flight of 'ckf1'"));
            Assert.Contains(logLines, l => l.Contains("split rules v4 links written tree=tp-ckf links=1"));
            Assert.DoesNotContain(logLines, l => l.Contains("split rules v4 append skipped"));
        }

        // The ending-rewrite twin: the same copy committed as an ending rewrite is never read as a
        // later flight: no piece, the committed instance not kept in place of the clone (the
        // clone replaces it, as a rewrite must), and the log says why.
        // catches: an ending rewrite run through the append (the rewrite lost as a duplicate, or
        // the clone's data appended as a flown chain piece).
        [Fact]
        public void CommitKind_EndingRewrite_TheSameCopy_IsNeverAppended_TheCloneReplaces()
        {
            CommitLinkShape("tp-ckr", "ckr1", out Recording oldTip, out RecordingTree live);
            Recording liveTip = live.Recordings["ckr1"];
            Assert.True(TreeCommitService.CommitTree(live, TreeCommitKind.EndingRewrite));
            RecordingTree after = Stored("tp-ckr");
            Assert.Single(after.Recordings);
            Assert.Same(liveTip, after.Recordings["ckr1"]);
            Assert.True(string.IsNullOrEmpty(oldTip.ChainId), "the committed row was not linked");
            Assert.Contains(logLines, l => l.Contains("split rules v4 append skipped for tree=tp-ckr")
                && l.Contains("ending rewrite"));
            Assert.DoesNotContain(logLines, l => l.Contains("split rules v4 append: later flight"));
        }

        // Review note 1 (step 4): the link writes the committed old tip only once the commit is
        // certain to go through. A live copy that lacks a committed recording (strict gate
        // refuses: incoming-missing-existing-ids) and whose later flight ends before that
        // recording's data (no flown-again evidence) is refused as a duplicate; the old tip is
        // then byte-equal to its committed self (chain fields, predicted tail, crew end states).
        // catches: the link written before the replace / union decision (a refused commit
        // damaging the committed row).
        [Fact]
        public void Link_ARefusedCommit_LeavesTheCommittedOldTipUntouched()
        {
            Recording c1 = Build("lr1", 0, Lko(3000));
            Terminal(c1, 3000);
            c1.OrbitSegments.Add(new OrbitSegment
            {
                startUT = 3000, endUT = 5000, bodyName = "Kerbin", semiMajorAxis = 680000, eccentricity = 0.006,
                meanAnomalyAtEpoch = 1.0, epoch = 3000, isPredicted = true,
            });
            c1.GhostVisualSnapshot = CrewSnapshot("Jebediah Kerman");
            c1.VesselSnapshot = CrewSnapshot("Jebediah Kerman");
            Recording other = Build("lr2", 0, Lko(100000));
            other.VesselPersistentId = 7272;
            Terminal(other, 100000);
            var tree = new RecordingTree { Id = "tp-lr", TreeName = "lr", RootRecordingId = "lr1", ActiveRecordingId = "lr1" };
            tree.AddOrReplaceRecording(c1);
            tree.AddOrReplaceRecording(other);
            CommitThroughTheRealPath(tree);
            CommittedListOptimizer.RunOptimizationPass();
            RecordingTree stored = Stored("tp-lr");
            Recording oldTip = stored.Recordings["lr1"];
            Assert.True(string.IsNullOrEmpty(oldTip.ChainId), "one row, no chain yet");
            KerbalsModule.PopulateCrewEndStates(oldTip, stored);
            Assert.NotNull(oldTip.CrewEndStates);
            Recording before = Recording.DeepClone(oldTip);
            string beforeBytes = Bytes(stored, "lr1");

            RecordingTree live = LiveCopy(stored);
            live.Recordings.Remove("lr2");
            live.RebuildBackgroundMap();
            Recording liveTip = live.Recordings["lr1"];
            FlyOn(liveTip, Build("lr-later", 3000, Burn(30), Rails(2000, "Kerbin", 900000, 0.05)));
            Terminal(liveTip, liveTip.EndUT);

            Assert.False(TreeCommitService.CommitTree(live));
            RecordingTree after = Stored("tp-lr");
            Assert.Same(oldTip, after.Recordings["lr1"]);
            Assert.Equal(2, after.Recordings.Count);
            Assert.True(string.IsNullOrEmpty(oldTip.ChainId), "a refused commit chained the old tip");
            Assert.Equal(before.ChainIndex, oldTip.ChainIndex);
            Assert.Equal(5000, oldTip.EndUT, 3);
            Assert.Contains(oldTip.OrbitSegments, s => s.isPredicted && s.endUT > 4999);
            Assert.NotNull(oldTip.CrewEndStates);
            Assert.Equal(before.CrewEndStatesResolved, oldTip.CrewEndStatesResolved);
            Assert.Equal(beforeBytes, Bytes(after, "lr1"));
            Assert.Contains(logLines, l => l.Contains("split rules v4 append: later flight of 'lr1'"));
            Assert.Contains(logLines, l => l.Contains("duplicate tree id='tp-lr' skipped"));
            Assert.Contains(logLines, l => l.Contains("split rules v4 links not written for tree=tp-lr"));
        }

        // ------------------------------------------------------------------ source gates

        private static string StrippedSource(string rel)
            => FrozenSource.StripComments(SourceTextCache.ReadAllText(Path.Combine(OptimizerRepeatPassSweepTests.RepoRoot(), rel)));

        // Design 5.4 reader audit, the commit callers: every production call of the tree commit
        // entry point, with the kind it passes, pinned. The three ending rewrites (owner rulings
        // Q13, the stock contradiction, P-STOCK / Q4d) commit a deep clone of a committed tree
        // and pass EndingRewrite; the scene-exit commit of the active tree and the pending-tree
        // commit are flights. In-game tests (fresh trees) are not production callers.
        // catches: a rewrite caller dropping its kind (its rewrite lost or appended as flight on
        // a version-4 row), or a new production commit caller nobody classified.
        [Fact]
        public void CommitCallers_EveryProductionCommitTreeCall_IsClassified()
        {
            string src = Path.Combine(OptimizerRepeatPassSweepTests.RepoRoot(), "Source", "Parsek");
            var found = new List<string>();
            var call = new Regex(@"(?<![\w.])(?:TreeCommitService\.)?CommitTree\(([^;{]*?)\)\s*[);]");
            foreach (string path in Directory.GetFiles(src, "*.cs", SearchOption.AllDirectories))
            {
                string rel = path.Substring(src.Length + 1).Replace('\\', '/');
                if (rel.StartsWith("InGameTests/", StringComparison.Ordinal)) continue;
                string raw = SourceTextCache.ReadAllText(path);
                if (!SourceScanText.HoldsAny(raw, "CommitTree(")) continue;
                string text = FrozenSource.StripComments(raw);
                foreach (Match m in call.Matches(text))
                {
                    string args = Regex.Replace(m.Groups[1].Value, @"\s+", " ").Trim();
                    // The declarations and the test-command verb (another method) are not calls.
                    if (args.StartsWith("RecordingTree ", StringComparison.Ordinal)
                        || args.StartsWith("ParsedCommand ", StringComparison.Ordinal) || args == "cmd")
                        continue;
                    found.Add(rel + ": " + args);
                }
            }
            found.Sort(StringComparer.Ordinal);
            var expected = new[]
            {
                "Controllers/ParsekFlightMergeFlow.cs: host.activeTree",
                "Controllers/ParsekScenario.VesselLifecycle.cs: clone, TreeCommitKind.EndingRewrite",
                "Recording/PredictedCrashReconciler.cs: clone, TreeCommitKind.EndingRewrite",
                "Recording/PredictedCrashReconciler.cs: clone, TreeCommitKind.EndingRewrite",
                "Recording/TreeCommitService.cs: pending",
            };
            Assert.Equal(expected, found.ToArray());
            // Every production file that deep-clones a committed tree and commits it rewrites.
            foreach (string path in Directory.GetFiles(src, "*.cs", SearchOption.AllDirectories))
            {
                string rel = path.Substring(src.Length + 1).Replace('\\', '/');
                if (rel.StartsWith("InGameTests/", StringComparison.Ordinal)) continue;
                string raw = SourceTextCache.ReadAllText(path);
                if (!SourceScanText.HoldsAny(raw, "CommitTree(clone")) continue;
                string text = FrozenSource.StripComments(raw);
                if (text.Contains("RecordingTree.DeepClone(") && text.Contains("CommitTree(clone"))
                    Assert.DoesNotContain("CommitTree(clone)", text);
            }
            string core = StrippedSource("Source/Parsek/Recording/TreeCommitService.cs");
            Assert.Contains("bool committed = CommitTreeCore(tree, kind);", core);
            Assert.Contains("if (ShouldRunLaterFlightAppend(RecordingStore.CommittedTrees[i], tree, kind,", core);
        }

        // Review note 1 (step 4), the order inside CommitTreeCore: the links are written only
        // behind the same predicates the replace gate and the flown-again union read, and before
        // either runs.
        // catches: the link written unconditionally again, or after the union re-indexed the
        // chain without the old tip.
        [Fact]
        public void Link_WrittenOnlyBehindTheCommitDecision_SourceOrder()
        {
            string core = StrippedSource("Source/Parsek/Recording/TreeCommitService.cs");
            int append = core.IndexOf("AppendLaterFlightsOfVersion4Rows(", StringComparison.Ordinal);
            int guard = core.IndexOf("if (ShouldReplaceCommittedTree(RecordingStore.CommittedTrees[i], tree, out _)", append, StringComparison.Ordinal);
            int flown = core.IndexOf("|| IsCommittedTreeFlownAgain(RecordingStore.CommittedTrees[i], tree, out _))", guard, StringComparison.Ordinal);
            int apply = core.IndexOf("ApplyLaterFlightLinks(version4Links, tree.Id);", flown, StringComparison.Ordinal);
            int strict = core.IndexOf("if (!ShouldReplaceCommittedTree(RecordingStore.CommittedTrees[i], tree, out var replaceReason))", StringComparison.Ordinal);
            int union = core.IndexOf("TryUnionFlownAgainCopy(", StringComparison.Ordinal);
            Assert.True(append > 0 && guard > append && flown > guard && apply > flown, "the link is not behind the decision");
            Assert.True(strict > apply && union > apply, "the link must be written before the replace / union runs");
            Assert.Equal(1, CountOf(core, "ApplyLaterFlightLinks("));
            string append4 = StrippedSource("Source/Parsek/Recording/TreeCommitService.LaterFlightAppend.cs");
            int body = append4.IndexOf("internal static HashSet<string> AppendLaterFlightsOfVersion4Rows(", StringComparison.Ordinal);
            int end = append4.IndexOf("internal static void ApplyLaterFlightLinks(", StringComparison.Ordinal);
            Assert.True(body > 0 && end > body);
            string appendBody = append4.Substring(body, end - body);
            Assert.DoesNotContain("oldTip.ChainId =", appendBody);
            Assert.DoesNotContain("DropPredictedPartAtLink(", appendBody);
            Assert.DoesNotContain("oldTip.CrewEndStates =", appendBody);
        }

        // Design 5.4 reader audit, the playback wiring of a linked old tip (review note 2): the
        // flight playback host stamps endIsLinkedOldTip from RecordingChainQueries.IsLinkedOldTip
        // into the frame's flags, and the engine's past-end path plays the ending effects only
        // through ShouldPlayEndingEffectsAtPastEnd (and passes the flag as the splash seam). The
        // pure halves have their own cells; these lines are what make them reach a ghost.
        // catches: the flag never stamped (a linked old tip explodes at its kept Destroyed past
        // its end) or the explosion called without the predicate.
        [Fact]
        public void LinkedOldTip_PlaybackWiring_Source()
        {
            string host = StrippedSource("Source/Parsek/Controllers/ParsekFlightPlaybackHost.cs");
            Assert.Equal(1, CountOf(host, "endIsLinkedOldTip = RecordingChainQueries.IsLinkedOldTip(rec),"));
            int flagsInit = host.LastIndexOf("flags[i] = new TrajectoryPlaybackFlags",
                host.IndexOf("endIsLinkedOldTip = RecordingChainQueries.IsLinkedOldTip(rec),", StringComparison.Ordinal),
                StringComparison.Ordinal);
            Assert.True(flagsInit > 0, "endIsLinkedOldTip is not stamped inside the per-frame flags initializer");

            string completion = StrippedSource("Source/Parsek/Ghost/GhostPlaybackEngine.Completion.cs");
            int pastEnd = completion.IndexOf("HandlePastEndGhost(", StringComparison.Ordinal);
            Assert.True(pastEnd >= 0, "HandlePastEndGhost not found");
            int guard = completion.IndexOf("if (ShouldPlayEndingEffectsAtPastEnd(f))", pastEnd, StringComparison.Ordinal);
            Assert.True(guard > pastEnd, "the past-end explosion is not guarded by ShouldPlayEndingEffectsAtPastEnd");
            string afterGuard = Regex.Replace(completion.Substring(guard, 200), @"\s+", " ");
            Assert.StartsWith("if (ShouldPlayEndingEffectsAtPastEnd(f)) TriggerExplosionIfDestroyed(state, traj, i, ctx.warpRate);",
                afterGuard);
            Assert.Equal(1, CountOf(completion, "TriggerExplosionIfDestroyed(state, traj, i, ctx.warpRate);"));
            Assert.Contains("endIsChainSeam: f.endIsLinkedOldTip);", completion);
            Assert.Contains("return !f.endIsLinkedOldTip;", completion);
        }
    }
}
