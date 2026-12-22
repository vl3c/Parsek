using System;
using System.Collections.Generic;
using System.IO;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The pre-ledger subject seed: per-experiment science a career collected before Parsek
    /// was installed must survive the per-subject science patch (it used to be written down to
    /// the post-install part, so the Science Archive lost it and the experiment paid again),
    /// while science any ledger row owns keeps today's patch behaviour.
    /// </summary>
    [Collection("Sequential")]
    public class PreLedgerSubjectSeedTests : IDisposable
    {
        private const string Subject = "crewReport@KerbinSrfLandedLaunchPad";
        private readonly List<string> logLines = new List<string>();
        private readonly string tempDir;

        public PreLedgerSubjectSeedTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            KspStatePatcher.SuppressUnityCallsForTesting = true;
            GameStateRecorder.SuppressResourceEvents = false;
            GameStateRecorder.IsReplayingActions = false;

            GameStateStore.ResetForTesting();
            RecordingStore.ResetForTesting();
            LedgerOrchestrator.ResetForTesting();
            GameStateRecorder.PendingScienceSubjects.Clear();

            tempDir = Path.Combine(Path.GetTempPath(),
                "parsek_subject_seed_test_" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(tempDir);
        }

        public void Dispose()
        {
            GameStateRecorder.PendingScienceSubjects.Clear();
            LedgerOrchestrator.ResetForTesting();
            RecordingStore.ResetForTesting();
            GameStateStore.ResetForTesting();
            KspStatePatcher.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            GameStateRecorder.SuppressResourceEvents = false;
            GameStateRecorder.IsReplayingActions = false;

            if (Directory.Exists(tempDir))
            {
                try { Directory.Delete(tempDir, true); }
                catch { }
            }
        }

        private string LedgerPath => Path.Combine(tempDir, "ledger.pgld");

        private static GameAction Earning(string subjectId, float awarded, float cap,
            double ut = 100.0, string recordingId = "recA")
        {
            return new GameAction
            {
                Type = GameActionType.ScienceEarning,
                UT = ut,
                RecordingId = recordingId,
                SubjectId = subjectId,
                ScienceAwarded = awarded,
                SubjectMaxValue = cap
            };
        }

        private static PreLedgerSubjectSeed.SubjectObservation Live(string id, float science, float cap)
        {
            return new PreLedgerSubjectSeed.SubjectObservation
            {
                SubjectId = id,
                Science = science,
                ScienceCap = cap
            };
        }

        private static PreLedgerSubjectSeed Seed(string id, double science, double cap)
        {
            return PreLedgerSubjectSeed.CreateCaptured(new[]
            {
                new KeyValuePair<string, PreLedgerSubjectSeed.Entry>(id,
                    new PreLedgerSubjectSeed.Entry { Science = science, Cap = cap })
            });
        }

        private static double Sci(PreLedgerSubjectSeed seed, string subjectId)
        {
            return seed.TryGet(subjectId, out var entry) ? entry.Science : 0.0;
        }

        // ================================================================
        // Capture (pure)
        // ================================================================

        [Fact]
        public void Capture_SeedsLiveScienceBeyondWhatAnyRowOrPendingSubjectOwns()
        {
            var notCounted = Earning("b", 2f, 20f);
            notCounted.Effective = false;
            var rows = new List<GameAction>
            {
                Earning("a", 3f, 10f),
                notCounted,                         // any state counts as the ledger's
                Earning("b", 1f, 24f),
                Earning("c", 9f, 10f),
                new GameAction { Type = GameActionType.ScienceSpending, NodeId = "basicRocketry", Cost = 5f }
            };
            var pending = new List<PendingScienceSubject>
            {
                new PendingScienceSubject { subjectId = "d", science = 4f, subjectMaxValue = 8f }
            };
            var live = new List<PreLedgerSubjectSeed.SubjectObservation>
            {
                Live("a", 7.5f, 10f),       // 4.5 before the ledger
                Live("b", 3.0f, 20f),       // all owned by rows (2 + 1)
                Live("c", 9.0005f, 10f),    // float noise
                Live("d", 6f, 8f),          // 2 beyond the pending flight
                Live("e", 0f, 12f),         // never collected
                Live("f", 5f, 0f)           // no row at all, cap unknown
            };

            var seed = PreLedgerSubjectSeed.Capture(live, rows, pending, out var stats);

            Assert.True(seed.Captured);
            Assert.Equal(3, seed.Subjects.Count);
            Assert.Equal(4.5, Sci(seed, "a"), 4);
            Assert.Equal(0.0, Sci(seed, "b"));
            Assert.Equal(0.0, Sci(seed, "c"));
            Assert.Equal(2.0, Sci(seed, "d"), 4);
            Assert.Equal(5.0, Sci(seed, "f"), 4);
            Assert.True(seed.TryGet("f", out var f));
            Assert.Equal(0.0, f.Cap);
            Assert.Equal(6, stats.SubjectsObserved);
            Assert.Equal(5, stats.SubjectsWithScience);
            Assert.Equal(3, stats.Seeded);
            Assert.Equal(1, stats.OwnedByLedger);
            Assert.Equal(1, stats.BelowNoise);
            Assert.Equal(11.5, stats.SeededScience, 4);
        }

        [Fact]
        public void Capture_CapIsTheLargerOfTheLiveAndTheRowCaps()
        {
            var rows = new List<GameAction> { Earning("a", 1f, 30f) };
            var seed = PreLedgerSubjectSeed.Capture(
                new[] { Live("a", 5f, 20f) }, rows, null, out _);
            Assert.True(seed.TryGet("a", out var entry));
            Assert.Equal(4.0, entry.Science, 4);
            Assert.Equal(30.0, entry.Cap, 4);
        }

        [Fact]
        public void Capture_AlwaysParsekSave_IsCapturedAndEmpty()
        {
            // A save that always ran Parsek: the patch kept every subject at its credited
            // total, which the rows' full awards cover.
            var rows = new List<GameAction> { Earning("a", 6f, 10f), Earning("a", 6f, 10f) };
            var seed = PreLedgerSubjectSeed.Capture(new[] { Live("a", 10f, 10f) }, rows, null, out var stats);
            Assert.True(seed.Captured);
            Assert.Equal(0, seed.Subjects.Count);
            Assert.Equal(1, stats.OwnedByLedger);
        }

        [Theory]
        [InlineData(false, false, false, "Instance is null")]
        [InlineData(true, false, false, "OnLoad has not run")]
        [InlineData(true, true, false, "subject list is unavailable")]
        [InlineData(true, true, true, null)]
        public void DescribeCaptureDeferral_WaitsForALoadedRnd(
            bool present, bool loaded, bool subjects, string expected)
        {
            string reason = PreLedgerSubjectSeed.DescribeCaptureDeferral(present, loaded, subjects);
            if (expected == null)
                Assert.Null(reason);
            else
                Assert.Contains(expected, reason);
        }

        [Theory]
        [InlineData(4.0, 10.0, 0.0, 4.0, 10.0)]   // seed under its own cap
        [InlineData(4.0, 0.0, 12.0, 4.0, 12.0)]   // the row's cap when the seed has none
        [InlineData(15.0, 10.0, 0.0, 10.0, 10.0)] // clamped to the cap
        [InlineData(5.0, 0.0, 0.0, 5.0, 0.0)]     // no cap known: the seed whole
        public void ResolveStart_StartsAtTheSeedUnderTheCap(
            double seed, double seedCap, double rowCap, double expectStart, double expectCap)
        {
            PreLedgerSubjectSeed.ResolveStart(seed, seedCap, rowCap, out double start, out double cap);
            Assert.Equal(expectStart, start, 6);
            Assert.Equal(expectCap, cap, 6);
        }

        // ================================================================
        // Walk
        // ================================================================

        [Fact]
        public void Module_SeededSubject_StartsAtItsSeedAndEarnsOnlyTheHeadroom()
        {
            var module = new ScienceModule();
            module.SetPreLedgerSubjectSeed(Seed(Subject, 4.0, 10.0));
            module.Reset();

            var row = Earning(Subject, 5f, 10f);
            module.ProcessAction(row);

            Assert.Equal(9.0, module.GetSubjectCredited(Subject), 4);
            Assert.Equal(4.0, module.GetAllSubjects()[Subject].SeededTotal, 4);
            Assert.Equal(5.0, (double)row.EffectiveScience, 4);

            // The cap counts the seed: R&D had 4 of 10 before the ledger.
            var second = Earning(Subject, 5f, 10f, ut: 200.0);
            module.ProcessAction(second);
            Assert.Equal(10.0, module.GetSubjectCredited(Subject), 4);
            Assert.Equal(1.0, (double)second.EffectiveScience, 4);
            Assert.Contains(logLines, l => l.Contains("[ScienceModule]")
                && l.Contains("starts from the pre-ledger seed")
                && l.Contains("subject=" + Subject));

            // Reset keeps the save-level seed: the next walk starts from it again.
            module.Reset();
            Assert.True(module.HasSubjectSeed);
            module.ProcessAction(Earning(Subject, 1f, 10f));
            Assert.Equal(5.0, module.GetSubjectCredited(Subject), 4);
        }

        [Fact]
        public void Module_WithoutSeed_BehavesAsBefore()
        {
            var module = new ScienceModule();
            module.Reset();
            Assert.False(module.HasSubjectSeed);
            module.ProcessAction(Earning(Subject, 5f, 10f));
            Assert.Equal(5.0, module.GetSubjectCredited(Subject), 4);
            Assert.Equal(0.0, module.GetAllSubjects()[Subject].SeededTotal);
        }

        // ================================================================
        // Patch target (pure)
        // ================================================================

        [Fact]
        public void ResolveSubjectPatchTarget_RowsLeftTheWalk_GoesBackToTheSeedNotZero()
        {
            var seed = Seed(Subject, 4.0, 3.0);

            Assert.Equal(9f, KspStatePatcher.ResolveSubjectPatchTarget(true, 9.0, seed, Subject, out bool a));
            Assert.False(a);

            float back = KspStatePatcher.ResolveSubjectPatchTarget(false, 0.0, seed, Subject, out bool b);
            Assert.True(b);
            Assert.Equal(3.0, (double)back, 4); // under the seed's cap

            Assert.Equal(0f, KspStatePatcher.ResolveSubjectPatchTarget(false, 0.0, seed, "other", out bool c));
            Assert.False(c);
            Assert.Equal(0f, KspStatePatcher.ResolveSubjectPatchTarget(false, 0.0, null, Subject, out bool d));
            Assert.False(d);
        }

        [Fact]
        public void PatchPerSubjectScience_SeedNotCaptured_SkipsBeforeTouchingAnything()
        {
            var module = new ScienceModule();
            module.ProcessAction(Earning(Subject, 5f, 10f));

            KspStatePatcher.PatchPerSubjectScience(module);

            Assert.Contains(logLines, l => l.Contains("[KspStatePatcher]")
                && l.Contains("pre-ledger subject seed not captured yet"));
            Assert.DoesNotContain(logLines, l => l.Contains("ResearchAndDevelopment.Instance is null"));
            Assert.DoesNotContain(logLines, l => l.Contains("PatchPerSubjectScience: patched="));
        }

        // ================================================================
        // Orchestrator capture
        // ================================================================

        [Fact]
        public void EnsurePreLedgerSubjectSeed_RndNotLoaded_DefersAndCapturesNothing()
        {
            LedgerOrchestrator.SubjectSeedProbeForTesting = () => new LedgerOrchestrator.SubjectSeedProbe
            {
                RndPresent = true,
                RndLoaded = false
            };

            Assert.False(LedgerOrchestrator.EnsurePreLedgerSubjectSeed());
            Assert.False(Ledger.SubjectSeed.Captured);
            Assert.Contains(logLines, l => l.Contains("[LedgerOrchestrator]")
                && l.Contains("PreLedgerSubjectSeed: deferring capture")
                && l.Contains("OnLoad has not run"));
        }

        [Fact]
        public void EnsurePreLedgerSubjectSeed_CapturesOnceFromLedgerAndPending()
        {
            Ledger.AddAction(Earning("a", 3f, 10f));
            GameStateRecorder.PendingScienceSubjects.Add(
                new PendingScienceSubject { subjectId = "b", science = 2f, subjectMaxValue = 8f });
            LedgerOrchestrator.SubjectSeedProbeForTesting = () => new LedgerOrchestrator.SubjectSeedProbe
            {
                RndPresent = true,
                RndLoaded = true,
                Subjects = new List<PreLedgerSubjectSeed.SubjectObservation>
                {
                    Live("a", 7f, 10f), Live("b", 2f, 8f), Live("c", 1.5f, 6f)
                }
            };

            Assert.True(LedgerOrchestrator.EnsurePreLedgerSubjectSeed());

            var seed = Ledger.SubjectSeed;
            Assert.True(seed.Captured);
            Assert.Equal(4.0, Sci(seed, "a"), 4);
            Assert.Equal(0.0, Sci(seed, "b"));
            Assert.Equal(1.5, Sci(seed, "c"), 4);
            Assert.Contains(logLines, l => l.Contains("[INFO][LedgerOrchestrator]")
                && l.Contains("PreLedgerSubjectSeed: captured")
                && l.Contains("seeded=2")
                && l.Contains("ownedByLedger=1")
                && l.Contains("pendingSubjects=1")
                && l.Contains("ids=[a, c]"));

            // Captured once: a later R&D (already patched from the ledger) never replaces it.
            LedgerOrchestrator.SubjectSeedProbeForTesting = () => new LedgerOrchestrator.SubjectSeedProbe
            {
                RndPresent = true,
                RndLoaded = true,
                Subjects = new List<PreLedgerSubjectSeed.SubjectObservation> { Live("z", 9f, 10f) }
            };
            Assert.True(LedgerOrchestrator.EnsurePreLedgerSubjectSeed());
            Assert.Same(seed, Ledger.SubjectSeed);
        }

        // catches: the first capture after a cold load into flight seeding the science an
        // active, uncommitted tree collected (stock already credited it to R&D, and the save's
        // PENDING_SCIENCE holds it): seeded, that science would count as earned before Parsek
        // and the flight's commit would credit it a second time.
        [Fact]
        public void ColdLoadIntoFlight_ActiveTreeUncommittedScience_IsNotSeeded()
        {
            string saveRoot = Path.Combine(tempDir, "save");
            Directory.CreateDirectory(saveRoot);
            RecordingPaths.SaveRootOverrideForTesting = saveRoot;
            try
            {
                // The save: a ledger written before the seed existed (no SUBJECT_SEED child),
                // one committed earning, and the active tree's uncommitted collection pending.
                Ledger.AddAction(Earning("a", 3f, 10f));
                ConfigNode ledgerNode = Ledger.BuildSaveNode();
                var pendingNode = GameStateRecorder.BuildPendingScienceNode(new List<PendingScienceSubject>
                {
                    new PendingScienceSubject
                    {
                        subjectId = "b", science = 4f, subjectMaxValue = 8f, recordingId = "active-tree-rec",
                        captureUT = 900.0
                    }
                });
                var scenarioNode = new ConfigNode("SCENARIO");
                scenarioNode.AddValue("name", "ParsekScenario");
                scenarioNode.AddValue("scene", "7, 5, 8, 6");
                scenarioNode.AddNode("RECORDING_TREE");
                scenarioNode.AddNode(ParsekScenario.BuildGameStateNode(
                    ledgerNode, new ConfigNode(GameStateStore.EventsNodeName),
                    new ConfigNode(MilestoneStore.MilestonesNodeName),
                    new ConfigNode(ParsekScenario.BaselinesNodeName), pendingNode, null));
                LedgerOrchestrator.ResetForTesting();
                GameStateRecorder.PendingScienceSubjects.Clear();
                Assert.False(Ledger.SubjectSeed.Captured);

                ParsekScenario.LoadGameStateFromNodeOrFiles(scenarioNode);
                Assert.Single(GameStateRecorder.PendingScienceSubjects);
                Assert.False(Ledger.SubjectSeed.Captured);

                // Live R&D after the load: 1 before Parsek on a, 3 committed; 2 before Parsek
                // on b plus the flight's 4; c before Parsek only.
                LedgerOrchestrator.SubjectSeedProbeForTesting = () => new LedgerOrchestrator.SubjectSeedProbe
                {
                    RndPresent = true,
                    RndLoaded = true,
                    Subjects = new List<PreLedgerSubjectSeed.SubjectObservation>
                    {
                        Live("a", 4f, 10f), Live("b", 6f, 8f), Live("c", 1.5f, 6f)
                    }
                };
                Assert.True(LedgerOrchestrator.EnsurePreLedgerSubjectSeed());

                var seed = Ledger.SubjectSeed;
                Assert.Equal(1.0, Sci(seed, "a"), 4);
                Assert.Equal(2.0, Sci(seed, "b"), 4);
                Assert.Equal(1.5, Sci(seed, "c"), 4);
                Assert.Contains(logLines, l => l.Contains("PreLedgerSubjectSeed: captured")
                    && l.Contains("pendingSubjects=1"));
            }
            finally
            {
                RecordingPaths.SaveRootOverrideForTesting = null;
                MilestoneStore.ResetForTesting();
            }
        }

        [Fact]
        public void RecalculateAndPatch_HandsTheSeedToTheWalk_RewoundRowStillLeaves()
        {
            // 4 science of the subject predate the ledger; the row after the cutoff is the
            // committed future's and still leaves the walk.
            Ledger.AddAction(Earning(Subject, 3f, 10f, ut: 100.0, recordingId: "recPast"));
            Ledger.AddAction(Earning(Subject, 2f, 10f, ut: 200.0, recordingId: "recFuture"));
            LedgerOrchestrator.SubjectSeedProbeForTesting = () => new LedgerOrchestrator.SubjectSeedProbe
            {
                RndPresent = true,
                RndLoaded = true,
                Subjects = new List<PreLedgerSubjectSeed.SubjectObservation> { Live(Subject, 9f, 10f) }
            };

            LedgerOrchestrator.RecalculateAndPatch(utCutoff: 150.0);

            Assert.True(LedgerOrchestrator.Science.HasSubjectSeed);
            Assert.Equal(4.0, Sci(Ledger.SubjectSeed, Subject), 4);
            Assert.Equal(7.0, LedgerOrchestrator.Science.GetSubjectCredited(Subject), 4);
        }

        [Fact]
        public void RecalculateAndPatch_BeforeCapture_LeavesTheModuleUnseeded()
        {
            LedgerOrchestrator.SubjectSeedProbeForTesting = () => new LedgerOrchestrator.SubjectSeedProbe();
            Ledger.AddAction(Earning(Subject, 3f, 10f));

            LedgerOrchestrator.RecalculateAndPatch();

            Assert.False(Ledger.SubjectSeed.Captured);
            Assert.False(LedgerOrchestrator.Science.HasSubjectSeed);
            Assert.Equal(3.0, LedgerOrchestrator.Science.GetSubjectCredited(Subject), 4);
        }

        // ================================================================
        // Persistence
        // ================================================================

        [Fact]
        public void SaveLoad_CapturedSeed_RoundTripsBesideTheActions()
        {
            Ledger.AddAction(Earning("a", 3f, 10f));
            Assert.True(Ledger.TrySetSubjectSeed(PreLedgerSubjectSeed.CreateCaptured(new[]
            {
                new KeyValuePair<string, PreLedgerSubjectSeed.Entry>("z@x",
                    new PreLedgerSubjectSeed.Entry { Science = 1.25, Cap = 0.0 }),
                new KeyValuePair<string, PreLedgerSubjectSeed.Entry>("a",
                    new PreLedgerSubjectSeed.Entry { Science = 4.1, Cap = 10.0 })
            })));

            Assert.True(Ledger.SaveToFile(LedgerPath));
            string text = File.ReadAllText(LedgerPath);
            Assert.Contains(PreLedgerSubjectSeed.NodeName, text);
            int firstSubject = text.IndexOf("id = a", StringComparison.Ordinal);
            Assert.True(firstSubject >= 0 && firstSubject
                < text.IndexOf("id = z@x", StringComparison.Ordinal), "subjects are written in ordinal order");

            Ledger.ResetForTesting();
            Assert.False(Ledger.SubjectSeed.Captured);
            Assert.True(Ledger.LoadFromFile(LedgerPath));

            Assert.Single(Ledger.Actions);
            var seed = Ledger.SubjectSeed;
            Assert.True(seed.Captured);
            Assert.Equal(2, seed.Subjects.Count);
            Assert.True(seed.TryGet("a", out var a));
            Assert.Equal(4.1, a.Science);
            Assert.Equal(10.0, a.Cap);
            Assert.Equal(1.25, Sci(seed, "z@x"));
        }

        [Fact]
        public void SaveLoad_CapturedEmptySeed_StaysCapturedAndAbsentSeedStaysAbsent()
        {
            Assert.True(Ledger.TrySetSubjectSeed(PreLedgerSubjectSeed.CreateCaptured(null)));
            Assert.True(Ledger.SaveToFile(LedgerPath));
            Ledger.ResetForTesting();
            Assert.True(Ledger.LoadFromFile(LedgerPath));
            Assert.True(Ledger.SubjectSeed.Captured);
            Assert.Equal(0, Ledger.SubjectSeed.Subjects.Count);

            Ledger.ResetForTesting();
            Ledger.AddAction(Earning("a", 3f, 10f));
            Assert.True(Ledger.SaveToFile(LedgerPath));
            Assert.DoesNotContain(PreLedgerSubjectSeed.NodeName, File.ReadAllText(LedgerPath));
            Assert.True(Ledger.LoadFromFile(LedgerPath));
            Assert.False(Ledger.SubjectSeed.Captured);
        }

        [Fact]
        public void Load_MalformedSeed_DropsBadEntriesAndCounts()
        {
            var root = new ConfigNode("LEDGER");
            var node = root.AddNode(PreLedgerSubjectSeed.NodeName);
            var good = node.AddNode(PreLedgerSubjectSeed.SubjectNodeName);
            good.AddValue(PreLedgerSubjectSeed.SubjectIdKey, "a");
            good.AddValue(PreLedgerSubjectSeed.ScienceKey, "2.5");
            var bad = node.AddNode(PreLedgerSubjectSeed.SubjectNodeName);
            bad.AddValue(PreLedgerSubjectSeed.SubjectIdKey, "b");
            bad.AddValue(PreLedgerSubjectSeed.ScienceKey, "x");
            var negative = node.AddNode(PreLedgerSubjectSeed.SubjectNodeName);
            negative.AddValue(PreLedgerSubjectSeed.SubjectIdKey, "c");
            negative.AddValue(PreLedgerSubjectSeed.ScienceKey, "-1");

            var seed = PreLedgerSubjectSeed.LoadFrom(root, out int malformed);
            Assert.False(seed.Captured);
            Assert.Equal(1, malformed);

            node.AddValue(PreLedgerSubjectSeed.CapturedKey, "True");
            seed = PreLedgerSubjectSeed.LoadFrom(root, out malformed);
            Assert.True(seed.Captured);
            Assert.Equal(1, seed.Subjects.Count);
            Assert.Equal(2.5, Sci(seed, "a"));
            Assert.Equal(2, malformed);
        }

        [Fact]
        public void ResetPaths_ClearTheSeed_ButARestoringClearKeepsIt()
        {
            Assert.True(Ledger.TrySetSubjectSeed(Seed("a", 1.0, 2.0)));

            Ledger.Clear();
            Assert.True(Ledger.SubjectSeed.Captured);

            Assert.True(Ledger.LoadFromFile(Path.Combine(tempDir, "missing.pgld")));
            Assert.False(Ledger.SubjectSeed.Captured);

            Assert.True(Ledger.TrySetSubjectSeed(PreLedgerSubjectSeed.CreateCaptured(null)));
            LedgerOrchestrator.ResetForTesting();
            Assert.False(Ledger.SubjectSeed.Captured);
        }

        [Fact]
        public void TrySetSubjectSeed_RefusesASecondCaptureAndANotCapturedSeed()
        {
            var first = Seed("a", 1.0, 2.0);
            Assert.False(Ledger.TrySetSubjectSeed(PreLedgerSubjectSeed.NotCaptured));
            Assert.True(Ledger.TrySetSubjectSeed(first));
            Assert.False(Ledger.TrySetSubjectSeed(Seed("b", 1.0, 2.0)));
            Assert.Same(first, Ledger.SubjectSeed);
        }
    }
}
