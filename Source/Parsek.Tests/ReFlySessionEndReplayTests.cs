using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The other ships of a re-flown mission go on replaying after the Re-Fly session ends in
    /// the world it was flown in (lane RF-29, todo REFLY-MERGE-LOSES-A-SHIP):
    /// <code>
    ///   lab [10..400] --undock, rewind point at 100-- tender [100..300]
    /// </code>
    /// The Re-Fly of the tender takes the lab out of the world and lands at UT 100, 90 s after
    /// the lab's recording starts, so the playhead never stands before the lab and only the
    /// session's exemption lets it replay.
    /// </summary>
    [Collection("Sequential")]
    public class ReFlySessionEndReplayTests : IDisposable
    {
        private const string TreeId = "tree_se";
        private const string SplitBp = "bp_se";
        private const string RpId = "rp_se";
        private const double RewindUT = 100.0;
        private const double MergeUT = 180.0;
        private const uint LabPid = 10u;
        private const uint TenderPid = 20u;
        private static readonly string LabGuid = new string('a', 32);
        private static readonly string OtherLaunchGuid = new string('b', 32);

        private readonly List<string> logLines = new List<string>();
        private readonly bool priorParsekLogSuppress;
        private readonly bool priorStoreSuppress;
        private List<(uint pid, string guid)> world = new List<(uint pid, string guid)> { (TenderPid, null) };

        public ReFlySessionEndReplayTests()
        {
            priorParsekLogSuppress = ParsekLog.SuppressLogging;
            priorStoreSuppress = RecordingStore.SuppressLogging;
            ResetAll();
            ParsekLog.SuppressLogging = false;
            RecordingStore.SuppressLogging = true;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            MergeJournalOrchestrator.DurableSaveForTesting = label => { };
            ParsekScenario.SessionEndWorldForTesting = () => world;
        }

        public void Dispose()
        {
            ResetAll();
            ParsekLog.SuppressLogging = priorParsekLogSuppress;
            RecordingStore.SuppressLogging = priorStoreSuppress;
        }

        private static void ResetAll()
        {
            MergeJournalOrchestrator.ResetTestOverrides();
            ParsekLog.ResetTestOverrides();
            RecordingStore.ResetForTesting();
            Ledger.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            ParsekScenario.ResetInstanceForTesting();
            SessionSuppressionState.ResetForTesting();
            PlaybackScopeTracker.ResetForTesting();
        }

        // ---------- the flight ----------------------------------------------

        private static TrajectoryPoint P(double ut) => new TrajectoryPoint { ut = ut, bodyName = "Kerbin" };

        private static Recording Rec(string id, uint pid, params double[] uts)
        {
            var rec = new Recording
            {
                RecordingId = id,
                VesselName = id,
                TreeId = TreeId,
                VesselPersistentId = pid,
                MergeState = MergeState.Immutable,
                TerminalStateValue = TerminalState.Orbiting,
            };
            foreach (double ut in uts) rec.Points.Add(P(ut));
            rec.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.ExoBallistic,
                referenceFrame = ReferenceFrame.Absolute,
                startUT = uts[0],
                endUT = uts[uts.Length - 1],
                sampleRateHz = 1f,
                minAltitude = float.NaN,
                maxAltitude = float.NaN,
                frames = uts.Select(P).ToList(),
            });
            return rec;
        }

        private static ParsekScenario InstallFlight(params Recording[] others)
        {
            Recording lab = Rec("lab", LabPid, 10.0, 100.0, 400.0);
            lab.RecordedVesselGuid = LabGuid;
            lab.ChildBranchPointId = SplitBp;
            Recording tender = Rec("tender", TenderPid, 100.0, 200.0, 300.0);
            tender.ParentBranchPointId = SplitBp;
            Recording attempt = Rec("attempt", TenderPid, 100.0, 120.0, MergeUT);
            attempt.MergeState = MergeState.NotCommitted;
            attempt.CreatingSessionId = "sess_se";
            attempt.ProvisionalForRpId = RpId;
            attempt.ParentBranchPointId = SplitBp;
            attempt.SupersedeTargetId = "tender";
            attempt.TerminalStateValue = TerminalState.Destroyed;

            var tree = new RecordingTree
            {
                Id = TreeId,
                TreeName = "Lab mission",
                RootRecordingId = "lab",
                BranchPoints = new List<BranchPoint>
                {
                    new BranchPoint
                    {
                        Id = SplitBp, Type = BranchPointType.Undock, UT = RewindUT,
                        ParentRecordingIds = new List<string> { "lab" },
                        ChildRecordingIds = new List<string> { "tender" },
                    },
                },
            };
            foreach (Recording rec in new[] { lab, tender, attempt }.Concat(others))
            {
                RecordingStore.AddRecordingWithTreeForTesting(rec);
                tree.AddOrReplaceRecording(rec);
            }
            RecordingStore.AddCommittedTreeForTesting(tree);

            var scenario = new ParsekScenario
            {
                RecordingSupersedes = new List<RecordingSupersedeRelation>(),
                LedgerTombstones = new List<LedgerTombstone>(),
                RewindPoints = new List<RewindPoint>
                {
                    new RewindPoint
                    {
                        RewindPointId = RpId, BranchPointId = SplitBp, UT = RewindUT,
                        ChildSlots = new List<ChildSlot>
                        {
                            new ChildSlot { SlotIndex = 0, OriginChildRecordingId = "lab", Controllable = true },
                            new ChildSlot { SlotIndex = 1, OriginChildRecordingId = "tender", Controllable = true },
                        },
                    },
                },
                ActiveReFlySessionMarker = new ReFlySessionMarker
                {
                    SessionId = "sess_se",
                    TreeId = TreeId,
                    ActiveReFlyRecordingId = "attempt",
                    OriginChildRecordingId = "tender",
                    SupersedeTargetId = "tender",
                    RewindPointId = RpId,
                    InvokedUT = MergeUT,
                    RewindPointUT = RewindUT,
                },
            };
            ParsekScenario.SetInstanceForTesting(scenario);
            scenario.BumpSupersedeStateVersion();
            EffectiveState.ResetCachesForTesting();
            return scenario;
        }

        private static Recording Committed(string id)
            => RecordingStore.CommittedRecordings.First(r => r.RecordingId == id);

        private static GhostReplayScope Scope(string id, ReFlySessionMarker marker = null)
            => GhostPlaybackLogic.ResolveReplayScope(Committed(id), false, MergeUT, marker, notePlayhead: true);

        private static void AssertReplays(string id)
        {
            GhostReplayScope scope = Scope(id);
            Assert.False(scope.HidesGhost, id + " draws no ghost");
            Assert.False(scope.HoldsSpawn, id + " puts no vessel into the world at its end");
        }

        private static void AssertStaysOut(string id)
        {
            Assert.False(PlaybackScopeTracker.IsInReplayScope(id), id + " is in replay scope");
        }

        // ---------- the merge ------------------------------------------------

        [Fact]
        public void Merge_ShipUnderWayAtTheRewindPoint_GoesOnReplaying_AndOutlivesARestart()
        {
            // catches: the lab "historical-not-replayed" from the merge on: no ghost, and its
            // vessel (crew included) never comes back.
            ParsekScenario scenario = InstallFlight();
            ReFlySessionMarker marker = scenario.ActiveReFlySessionMarker;
            Assert.False(Scope("lab", marker).HidesGhost);
            AssertStaysOut("lab");
            var latchedAtSave = new List<string>();
            var saved = new ConfigNode("PARSEK");
            MergeJournalOrchestrator.DurableSaveForTesting = label =>
            {
                latchedAtSave.Add(label + "=" + PlaybackScopeTracker.IsInReplayScope("lab"));
                PlaybackScopeTracker.SaveInto(saved);
            };

            Assert.True(MergeJournalOrchestrator.RunMerge(marker, Committed("attempt")));

            Assert.Null(scenario.ActiveReFlySessionMarker);
            AssertReplays("lab");
            Assert.Contains(latchedAtSave, l => l.StartsWith("durable2") && l.EndsWith("=True"));
            Assert.Contains(scenario.RecordingSupersedes, r => r.OldRecordingId == "tender");
            AssertStaysOut("tender");
            AssertStaysOut("attempt");
            Assert.Contains(logLines, l => l.Contains("[Rewind]") && l.Contains("Re-Fly session end (merged): 'lab'")
                && l.Contains("it stays in replay scope"));

            PlaybackScopeTracker.ResetForTesting();
            Assert.True(Scope("lab").HoldsSpawn);
            PlaybackScopeTracker.InstallFromSave(saved, "restart");
            AssertReplays("lab");
        }

        [Fact]
        public void Merge_ShipStillInTheWorld_IsNotReplayedBesideItself()
        {
            ParsekScenario scenario = InstallFlight();
            world.Add((LabPid, LabGuid));

            Assert.True(MergeJournalOrchestrator.RunMerge(scenario.ActiveReFlySessionMarker, Committed("attempt")));

            AssertStaysOut("lab");
            Assert.Contains(logLines, l => l.Contains("Re-Fly session end (merged): tree=") && l.Contains("inWorld=1"));
        }

        [Fact]
        public void Merge_AnotherLaunchOfTheSameCraftInTheWorld_DoesNotStandForTheShip()
        {
            ParsekScenario scenario = InstallFlight();
            world.Add((LabPid, OtherLaunchGuid));

            Assert.True(MergeJournalOrchestrator.RunMerge(scenario.ActiveReFlySessionMarker, Committed("attempt")));

            AssertReplays("lab");
        }

        [Fact]
        public void MergeFinishedOnLoad_KeepsTheShip()
        {
            ParsekScenario scenario = InstallFlight();
            scenario.ActiveMergeJournal = new MergeJournal
            {
                JournalId = "mj_se",
                SessionId = "sess_se",
                TreeId = TreeId,
                Phase = MergeJournal.Phases.TreeMerge,
                StartedRealTime = "2026-12-27T10:00:00.0000000Z",
            };

            Assert.True(MergeJournalOrchestrator.RunFinisher());

            Assert.Null(scenario.ActiveReFlySessionMarker);
            AssertReplays("lab");
            AssertStaysOut("tender");
        }

        // ---------- the ends without a merge ----------------------------------

        [Fact]
        public void MergeDialogDiscard_KeepsTheShip_AndTheOldFlight()
        {
            // The old tender stays the timeline's tender, and its ship left the world with the
            // discarded attempt.
            ParsekScenario scenario = InstallFlight();
            world.Clear();
            RecordingTree tree = RecordingStore.CommittedTrees.First(t => t.Id == TreeId);
            RecordingStore.SaveGameForTesting = (name, folder, mode) => name;
            try
            {
                Assert.True(MergeDialog.TryDiscardActiveReFlyAttempt(tree));
            }
            finally
            {
                RecordingStore.SaveGameForTesting = null;
            }

            Assert.Null(scenario.ActiveReFlySessionMarker);
            AssertReplays("lab");
            AssertReplays("tender");
        }

        [Fact]
        public void SessionClosedByTheLoad_KeepsTheShip()
        {
            ParsekScenario scenario = InstallFlight();
            scenario.ActiveReFlySessionMarker.RewindPointId = "rp_gone";

            LoadTimeSweep.Run();

            Assert.Null(scenario.ActiveReFlySessionMarker);
            AssertReplays("lab");
        }

        [Fact]
        public void ConcludedWithNothingToReplace_KeepsTheShip()
        {
            ParsekScenario scenario = InstallFlight();
            Recording attempt = Committed("attempt");
            attempt.Points.Clear();
            attempt.TrackSections.Clear();

            Assert.True(SupersedeCommit.ConcludeRetiredProvisional(
                scenario.ActiveReFlySessionMarker, attempt, "PruneZeroPointLeaves"));

            Assert.Null(scenario.ActiveReFlySessionMarker);
            AssertReplays("lab");
        }

        // ---------- the decision ---------------------------------------------

        private static RewindSpawnScope.SessionTreeReplayPlan Resolve(
            IReadOnlyList<Recording> recordings, Recording mergedAttempt = null, double landingUT = RewindUT,
            IReadOnlyList<(uint pid, string guid)> worldVessels = null, ICollection<string> inactive = null,
            Func<string, bool> inScope = null)
            => RewindSpawnScope.ResolveSessionTreeReplays(
                recordings, TreeId, landingUT, inactive, worldVessels, mergedAttempt, inScope);

        private static string[] Ids(RewindSpawnScope.SessionTreeReplayPlan plan)
            => plan.Replaying.Select(r => r.RecordingId).ToArray();

        [Fact]
        public void Resolve_OnlyWhatSpansTheLanding()
        {
            Recording other = Rec("other-mission", 40u, 10.0, 400.0);
            other.TreeId = "tree_other";
            var plan = Resolve(new[]
            {
                Rec("ended", 30u, 10.0, 90.0),
                Rec("ends-at", 31u, 10.0, 100.0),
                Rec("spans", 32u, 10.0, 100.1),
                Rec("starts-at", 33u, 100.0, 400.0),
                Rec("later", 34u, 100.5, 400.0),
                other, null,
            });

            Assert.Equal(new[] { "spans", "starts-at" }, Ids(plan));
            Assert.Equal(5, plan.Examined);
            Assert.Equal(3, plan.NotUnderWay);
        }

        [Fact]
        public void Resolve_ShipInSeveralPieces_TakesThePieceUnderWay()
        {
            // The later pieces latch themselves: the playhead stands before their start.
            var pieces = new[]
            {
                Rec("lab-1", LabPid, 10.0, 60.0),
                Rec("lab-2", LabPid, 60.0, 150.0),
                Rec("lab-3", LabPid, 150.0, 400.0),
            };
            Assert.Equal(new[] { "lab-2" }, Ids(Resolve(pieces)));
            GhostPlaybackLogic.ResolveReplayScope(pieces[2], false, RewindUT, null, notePlayhead: true);
            Assert.True(PlaybackScopeTracker.IsInReplayScope("lab-3"));
        }

        [Fact]
        public void Resolve_ParentAnchoredChild_IsAShipLikeAnyOther()
        {
            Recording child = Rec("probe", 50u, 80.0, 300.0);
            child.ParentAnchorRecordingId = "lab";
            Recording debris = Rec("stage", 51u, 80.0, 140.0);
            debris.ParentAnchorRecordingId = "lab";
            debris.IsDebris = true;
            Assert.Equal(new[] { "probe", "stage" }, Ids(Resolve(new[] { child, debris })));
        }

        [Fact]
        public void Resolve_LeavesOutTheReplacedTheReflownAndTheOnesAlreadyIn()
        {
            Recording attempt = Rec("attempt", TenderPid, 100.0, 180.0);
            var recordings = new[]
            {
                Rec("tender-head", TenderPid, 90.0, 100.5),
                Rec("replaced", 30u, 10.0, 400.0),
                Rec("in-scope", 31u, 10.0, 400.0),
                Rec("lab", LabPid, 10.0, 400.0),
                attempt,
            };
            var plan = Resolve(recordings, attempt, inactive: new[] { "replaced" }, inScope: id => id == "in-scope");
            Assert.Equal(new[] { "lab" }, Ids(plan));
            Assert.Equal(2, plan.OwnShip);
            Assert.Equal(1, plan.Inactive);
            Assert.Equal(1, plan.AlreadyInScope);

            // With no merge the old flight is the timeline's: its piece replays again.
            Assert.Contains("tender-head", Ids(Resolve(recordings)));
        }

        [Fact]
        public void Resolve_UnknownLandingOrTree_TakesNothing()
        {
            var recordings = new[] { Rec("lab", LabPid, 10.0, 400.0) };
            Assert.Empty(Resolve(recordings, landingUT: double.NaN).Replaying);
            Assert.Empty(Resolve(recordings, landingUT: 0.0).Replaying);
            Assert.Empty(Resolve(null).Replaying);
            Assert.Empty(RewindSpawnScope.ResolveSessionTreeReplays(
                recordings, null, RewindUT, null, null, null, null).Replaying);
        }

        [Theory]
        [InlineData(100.0, 180.0, 100.0)]
        [InlineData(double.NaN, 180.0, 180.0)]
        [InlineData(0.0, 180.0, 180.0)]
        [InlineData(double.NaN, double.NaN, double.NaN)]
        [InlineData(0.0, 0.0, double.NaN)]
        public void LandingUT_IsTheRewindPointsElseTheInvocations(double rp, double invoked, double expected)
        {
            Assert.Equal(expected, RewindSpawnScope.ResolveSessionLandingUT(rp, invoked));
        }

        [Fact]
        public void UnknownTree_LogsAndTakesNothing()
        {
            Assert.Equal(0, ParsekScenario.KeepSessionTreeReplaying(null, null, false, "x"));
            Assert.Equal(0, ParsekScenario.KeepSessionTreeReplaying(null, RewindUT, null, false, "refly-failed-after-load"));
            Assert.Contains(logLines, l => l.Contains("[WARN][Rewind]")
                && l.Contains("Re-Fly session end (refly-failed-after-load): tree=<none>"));
        }

        [Fact]
        public void UnreadableWorld_KeepsTheShip()
        {
            ParsekScenario scenario = InstallFlight();
            ParsekScenario.SessionEndWorldForTesting = () => null;
            Assert.True(ParsekScenario.KeepSessionTreeReplaying(
                scenario.ActiveReFlySessionMarker, Committed("attempt"), false, "merged") > 0);
            AssertReplays("lab");
            Assert.Contains(logLines, l => l.Contains("worldVessels=unreadable"));
        }
    }
}
