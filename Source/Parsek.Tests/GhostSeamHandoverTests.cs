using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using HarmonyLib;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Chain seams hand the built ghost on instead of building it again (todo
    /// SEAM-GHOST-HANDOVER): the decision with one cell a refusal, the comparison made ahead of
    /// the seam, and the transfer itself in the engine. The look after it is the in-game category
    /// GhostSeamHandover.
    /// </summary>
    [Collection("Sequential")]
    public class GhostSeamHandoverTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public GhostSeamHandoverTests()
        {
            ParsekLog.ResetTestOverrides();
            RecordingStore.ResetForTesting();
            GhostPlaybackLogic.ResetForTesting();
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose()
        {
            RecordingStore.ResetForTesting();
            GhostPlaybackLogic.ResetForTesting();
            ParsekLog.ResetTestOverrides();
        }

        // ---- the pair ----

        private static GhostSeamPairFacts GoodPair() => new GhostSeamPairFacts
        {
            hasDirectPredecessor = true,
            primaryBranch = true,
            sameLaunch = true,
            sameParentAnchor = true,
            gapSeconds = 0.0,
            bothHaveStartSnapshots = true,
            snapshotsEqual = true,
        };

        private static GhostSeamRefusal Pair(Func<GhostSeamPairFacts, GhostSeamPairFacts> change)
            => GhostSeamHandover.DecidePair(change(GoodPair()));

        [Fact] public void Pair_AllChecksPass_IsHandedOver() => Assert.Equal(GhostSeamRefusal.None, Pair(f => f));
        [Fact] public void Pair_NoDirectPredecessor() => Assert.Equal(GhostSeamRefusal.NoDirectPredecessor, Pair(f => { f.hasDirectPredecessor = false; return f; }));
        [Fact] public void Pair_SideBranch() => Assert.Equal(GhostSeamRefusal.SideBranch, Pair(f => { f.primaryBranch = false; return f; }));
        [Fact] public void Pair_ReFlyFork() => Assert.Equal(GhostSeamRefusal.ReFlyFork, Pair(f => { f.reFlyFork = true; return f; }));
        [Fact] public void Pair_OtherVessel() => Assert.Equal(GhostSeamRefusal.OtherVessel, Pair(f => { f.sameLaunch = false; return f; }));
        [Fact] public void Pair_EvaKerbal() => Assert.Equal(GhostSeamRefusal.EvaKerbal, Pair(f => { f.evaKerbal = true; return f; }));
        [Fact] public void Pair_SeatDismount() => Assert.Equal(GhostSeamRefusal.SeatDismount, Pair(f => { f.seatDismount = true; return f; }));
        [Fact] public void Pair_PredecessorHasItsOwnEnding() => Assert.Equal(GhostSeamRefusal.PredecessorHasEnding, Pair(f => { f.predecessorHasEnding = true; return f; }));
        [Fact] public void Pair_Looped() => Assert.Equal(GhostSeamRefusal.Looped, Pair(f => { f.looped = true; return f; }));
        [Fact] public void Pair_AnotherParentAnchor() => Assert.Equal(GhostSeamRefusal.ParentAnchorDiffers, Pair(f => { f.sameParentAnchor = false; return f; }));
        [Fact] public void Pair_NoStartSnapshot() => Assert.Equal(GhostSeamRefusal.NoStartSnapshot, Pair(f => { f.bothHaveStartSnapshots = false; return f; }));
        [Fact] public void Pair_ADockedPartTurnsForTheFirstTime() => Assert.Equal(GhostSeamRefusal.JointTurnsDiffer, Pair(f => { f.newJointTurns = true; return f; }));
        [Fact] public void Pair_SnapshotDiffers() => Assert.Equal(GhostSeamRefusal.SnapshotDiffers, Pair(f => { f.snapshotsEqual = false; return f; }));

        [Theory]
        [InlineData(0.009, GhostSeamRefusal.None)]
        [InlineData(-0.009, GhostSeamRefusal.None)]
        [InlineData(0.02, GhostSeamRefusal.TimeGap)]
        [InlineData(double.NaN, GhostSeamRefusal.TimeGap)]
        [InlineData(double.PositiveInfinity, GhostSeamRefusal.TimeGap)]
        [InlineData(-0.06, GhostSeamRefusal.TimeOverlap)]
        internal void Pair_Gap(double gap, GhostSeamRefusal expected)
            => Assert.Equal(expected, Pair(f => { f.gapSeconds = gap; return f; }));

        // ---- the two ghosts ----

        private static GhostSeamLiveFacts GoodLive() => new GhostSeamLiveFacts
        { predecessorBuilt = true, predecessorEnded = true, predecessorSnapshotCurrent = true };

        private static GhostSeamRefusal Live(Func<GhostSeamLiveFacts, GhostSeamLiveFacts> change)
            => GhostSeamHandover.DecideLive(change(GoodLive()));

        [Fact] public void Live_AllChecksPass_IsHandedOver() => Assert.Equal(GhostSeamRefusal.None, Live(f => f));
        [Fact] public void Live_NotBuilt() => Assert.Equal(GhostSeamRefusal.PredecessorNotBuilt, Live(f => { f.predecessorBuilt = false; return f; }));
        [Fact] public void Live_StillPlaying() => Assert.Equal(GhostSeamRefusal.PredecessorStillPlaying, Live(f => { f.predecessorEnded = false; return f; }));
        [Fact] public void Live_SnapshotReplaced() => Assert.Equal(GhostSeamRefusal.PredecessorSnapshotReplaced, Live(f => { f.predecessorSnapshotCurrent = false; return f; }));
        [Fact] public void Live_LoopCopy() => Assert.Equal(GhostSeamRefusal.PredecessorIsLoopCopy, Live(f => { f.predecessorIsLoopCopy = true; return f; }));
        [Fact] public void Live_Exploded() => Assert.Equal(GhostSeamRefusal.PredecessorExploded, Live(f => { f.predecessorExploded = true; return f; }));
        [Fact] public void Live_Simplified() => Assert.Equal(GhostSeamRefusal.PredecessorSimplified, Live(f => { f.predecessorSimplified = true; return f; }));
        [Fact] public void Live_ActivationHold() => Assert.Equal(GhostSeamRefusal.ActivationHold, Live(f => { f.successorHeldHidden = true; return f; }));

        [Fact]
        public void EveryRefusal_HasItsOwnToken()
        {
            var tokens = Enum.GetValues(typeof(GhostSeamRefusal)).Cast<GhostSeamRefusal>()
                .Select(GhostSeamHandover.Token).ToList();
            Assert.DoesNotContain("unknown", tokens);
            Assert.Equal(tokens.Count, tokens.Distinct().Count());
        }

        // ---- the facts read of two recordings ----

        private static ConfigNode Snapshot(string part = "mk1pod.v2")
        {
            var node = new ConfigNode("VESSEL");
            ConfigNode p = node.AddNode("PART");
            p.AddValue("name", part);
            p.AddValue("persistentId", "100000");
            return node;
        }

        internal static Recording Piece(string id, int chainIndex, double startUT, double endUT)
        {
            return new Recording
            {
                RecordingId = id,
                VesselName = "Ship",
                VesselPersistentId = 77,
                RecordedVesselGuid = "0123456789abcdef0123456789abcdef",
                ChainId = "chain-1",
                ChainIndex = chainIndex,
                GhostVisualSnapshot = Snapshot(),
                Points = new List<TrajectoryPoint>
                {
                    new TrajectoryPoint { ut = startUT, bodyName = "Kerbin" },
                    new TrajectoryPoint { ut = endUT, bodyName = "Kerbin" },
                },
            };
        }

        private static GhostSeamRefusal DecideRecordings(Action<Recording, Recording> change)
        {
            Recording a = Piece("a", 0, 100.0, 200.0), b = Piece("b", 1, 200.0, 300.0);
            change(a, b);
            GhostSeamPairFacts facts = ParsekFlightPlaybackHost.ReadSeamPairFacts(a, b);
            facts.snapshotsEqual = true;
            return GhostSeamHandover.DecidePair(facts);
        }

        [Fact]
        public void Facts_OfTwoPiecesOfOneFlight() => Assert.Equal(GhostSeamRefusal.None, DecideRecordings((a, b) => { }));

        public static IEnumerable<object[]> RecordingRefusals()
        {
            Func<Action<Recording, Recording>, GhostSeamRefusal, object[]> row = (c, r) => new object[] { c, r };
            yield return row((a, b) => b.ChainBranch = 1, GhostSeamRefusal.SideBranch);
            yield return row((a, b) => b.CreatingSessionId = "sess", GhostSeamRefusal.ReFlyFork);
            yield return row((a, b) => b.VesselPersistentId = 78, GhostSeamRefusal.OtherVessel);
            yield return row((a, b) => b.RecordedVesselGuid = "fedcba9876543210fedcba9876543210", GhostSeamRefusal.OtherVessel);
            yield return row((a, b) => b.EvaCrewName = "Jebediah Kerman", GhostSeamRefusal.EvaKerbal);
            yield return row((a, b) => a.TerminalStateValue = TerminalState.Orbiting, GhostSeamRefusal.PredecessorHasEnding);
            yield return row((a, b) => b.PartEvents.Add(new PartEvent { eventType = PartEventType.RoboticMotionStarted, moduleIndex = JointTurn.PortJointBase }), GhostSeamRefusal.JointTurnsDiffer);
            yield return row((a, b) => a.LoopPlayback = true, GhostSeamRefusal.Looped);
            yield return row((a, b) => b.LoopPlayback = true, GhostSeamRefusal.Looped);
            yield return row((a, b) => b.ParentAnchorRecordingId = "p", GhostSeamRefusal.ParentAnchorDiffers);
            yield return row((a, b) => b.Points[0] = new TrajectoryPoint { ut = 200.2, bodyName = "Kerbin" }, GhostSeamRefusal.TimeGap);
            yield return row((a, b) => b.Points[0] = new TrajectoryPoint { ut = 199.8, bodyName = "Kerbin" }, GhostSeamRefusal.TimeOverlap);
            yield return row((a, b) => a.GhostVisualSnapshot = null, GhostSeamRefusal.NoStartSnapshot);
            yield return row((a, b) => b.GhostVisualSnapshot = null, GhostSeamRefusal.NoStartSnapshot);
        }

        [Theory]
        [MemberData(nameof(RecordingRefusals))]
        public void Facts_RefuseFromTheRecordingsThemselves(object change, object expected)
            => Assert.Equal((GhostSeamRefusal)expected, DecideRecordings((Action<Recording, Recording>)change));

        // ---- the comparison ahead of the seam ----

        [Fact]
        public void Memo_ComparesAPairOnce_AndAgainAfterAReplacedSnapshotOrAChangedList()
        {
            var memo = new GhostSeamSnapshotMemo();
            ConfigNode a = Snapshot(), b = Snapshot();
            int compares = 0;
            Func<ConfigNode, ConfigNode, bool> compare = (x, y) =>
            { compares++; return RecordingSidecarStore.ConfigNodesEquivalent(x, y); };

            memo.SyncToListVersion(1);
            Assert.True(memo.Resolve("b", a, b, compare, out bool now));
            Assert.True(now);
            Assert.True(memo.Resolve("b", a, b, compare, out now));
            Assert.False(now);
            Assert.Equal(1, compares);

            // Another node in the place of either one: the old answer is not its answer.
            ConfigNode other = Snapshot("probeCoreOcto.v2");
            Assert.False(memo.Resolve("b", a, other, compare, out now));
            Assert.True(now);
            Assert.False(memo.Resolve("b", other, b, compare, out now));
            Assert.True(now);

            Assert.False(memo.SyncToListVersion(1));
            Assert.True(memo.TryGet("b", other, b, out _));
            Assert.True(memo.SyncToListVersion(2));
            Assert.False(memo.TryGet("b", other, b, out _));
            Assert.False(memo.Resolve("b", null, b, compare, out now));
        }

        private static ParsekFlight Host()
        {
            var host = (ParsekFlight)FormatterServices.GetUninitializedObject(typeof(ParsekFlight));
            host.engine = new GhostPlaybackEngine(null);
            return host;
        }

        [Fact]
        public void Host_ComparesAheadOfTheSeam_AndAnswersForTheDirectPredecessor()
        {
            RecordingStore.AddRecordingWithTreeForTesting(Piece("a", 0, 100.0, 200.0));
            RecordingStore.AddRecordingWithTreeForTesting(Piece("b", 1, 200.0, 300.0));
            RecordingStore.AddRecordingWithTreeForTesting(Piece("c", 2, 300.0, 400.0));
            IReadOnlyList<Recording> committed = RecordingStore.CommittedRecordings;
            ParsekFlightPlaybackHost host = Host().PlaybackHost;

            host.CompareSeamSnapshotsAhead(committed, 1);
            host.CompareSeamSnapshotsAhead(committed, 1);
            host.CompareSeamSnapshotsAhead(committed, 1);
            Assert.Contains(logLines, l => l.Contains("[Engine]")
                && l.Contains("Chain seam snapshots compared ahead: pairs=2 equal=2"));

            GhostSeamPair pair = host.ResolveSeamHandoverPair(1);
            Assert.Equal(GhostSeamRefusal.None, pair.refusal);
            Assert.Equal(0, pair.predecessorIndex);
            Assert.Same(committed[0].GhostVisualSnapshot, pair.predecessorSnapshot);
            Assert.Equal(1, host.ResolveSeamHandoverPair(2).predecessorIndex);
            Assert.Equal(GhostSeamRefusal.NoDirectPredecessor, host.ResolveSeamHandoverPair(0).refusal);

            // A replaced snapshot without a list change is compared again at the seam.
            committed[1].GhostVisualSnapshot = Snapshot("probeCoreOcto.v2");
            Assert.Equal(GhostSeamRefusal.SnapshotDiffers, host.ResolveSeamHandoverPair(1).refusal);
        }

        /// <summary>The pieces of every committed fixture save: how many seams hand over, and what
        /// refuses the rest. In two halves: one walk over all of them took over 10 s on a busy PC runner.
        /// A pair that is in saves of both halves counts in each.</summary>
        [Theory]
        [InlineData(0, "none=55 predecessor-has-ending=1 time-gap=2")]
        [InlineData(1, "none=53 predecessor-has-ending=8 time-gap=1 time-overlap=2")]
        public void Fixtures_TheRefusalsOfEveryPair(int half, string expected)
        {
            var done = new HashSet<string>();
            var counts = new SortedDictionary<string, int>(StringComparer.Ordinal);
            try
            {
                ParsekLog.SuppressLogging = true;
                foreach (string dir in OptimizerRepeatPassSweepTests.FixtureSaveDirs().Where(d => Path.GetFileName(d).Sum(c => c) % 2 == half))
                {
                    if (!SplitRuleV4Phase0Tests.Load(dir, 0, snapshots: false)) continue;
                    foreach (Recording rec in RecordingStore.CommittedRecordings)
                    {
                        Recording pred = RecordingChainQueries.GetChainPredecessor(rec);
                        if (pred == null || !done.Add(pred.RecordingId + ">" + rec.RecordingId)) continue;
                        // The snapshots are compared whole, so with their parts, and only a pair's own
                        // two are read: they are nearly all of a fixture load.
                        SplitRuleV4Phase0Tests.LoadSnapshots(dir, new[] { pred, rec }, withoutParts: false);
                        GhostSeamPairFacts facts = ParsekFlightPlaybackHost.ReadSeamPairFacts(pred, rec);
                        facts.snapshotsEqual = facts.bothHaveStartSnapshots && RecordingSidecarStore.ConfigNodesEquivalent(
                            pred.GhostVisualSnapshot, rec.GhostVisualSnapshot);
                        string token = GhostSeamHandover.Token(GhostSeamHandover.DecidePair(facts));
                        counts.TryGetValue(token, out int n);
                        counts[token] = n + 1;
                    }
                }
            }
            finally { OptimizerRepeatPassSweepTests.Reset(); }
            string found = string.Join(" ", counts.Select(c => c.Key + "=" + c.Value));
            // moho2-landing-stock adds six handing-over seams (58 before it), duna-direct-landing-recorded five,
            // minmus-kpark-duna-recorded one (its only cut, at the Kerbin capture burn),
            // minmus-ground-duna-recorded two (ground to climb, climb to space), duna-aerocapture-recorded three
            // (the last into Duna's air), duna-long-park-landing-recorded five, minmus-first-station four
            // (MDK-0's flight from the pad to Minmus), duna-station-ike-recorded three (the hop to Ike);
            // minmus-station-recorded one ending (the ship docked at the Minmus station);
            // duna-station-landing-recorded three (one lap, the way down, the ground);
            // sun-orbit-dres-recorded two (the burn round the Sun, the edge of Dres);
            // ike-station-recorded one ending (the ship docked at the Ike station).
            Assert.True(found == expected, found);
        }

        // ---- the transfer in the engine ----

        internal static T Uninitialized<T>(bool alive = true) where T : UnityEngine.Object
        {
            var obj = (T)FormatterServices.GetUninitializedObject(typeof(T));
            if (alive)
                typeof(UnityEngine.Object).GetField("m_CachedPtr", BindingFlags.Instance | BindingFlags.NonPublic)
                    .SetValue(obj, new IntPtr(1));
            return obj;
        }

        internal sealed class Seam
        {
            public GhostPlaybackEngine Engine;
            public Recording A = Piece("a", 0, 100.0, 200.0), B = Piece("b", 1, 200.0, 300.0);
            public GhostPlaybackState Old, New;
            public GameObject Ghost;
            public int Destroyed;
            public List<GameObject> DestroyedGhosts = new List<GameObject>();

            public bool HandOver(double ut = 200.02) => Engine.TryHandOverSeamGhost(1, B, New, ut);
        }

        /// <summary>Piece a's ghost built, its end found this frame, piece b's spawn under way.</summary>
        internal static Seam MakeSeam(bool predecessorEnded = true)
        {
            var s = new Seam { Ghost = Uninitialized<GameObject>() };
            s.Engine = new GhostPlaybackEngine(null);
            s.Engine.DestroyGhostResourcesOverrideForTesting = st => { s.Destroyed++; s.DestroyedGhosts.Add(st.ghost); };
            s.Old = new GhostPlaybackState
            {
                vesselName = "Ship",
                ghost = s.Ghost,
                cameraPivot = Uninitialized<Transform>(),
                horizonProxy = Uninitialized<Transform>(),
                partEventIndex = 9,
            };
            s.Old.SetDecoupleSnapshot(s.A.GhostVisualSnapshot);
            s.New = new GhostPlaybackState
            {
                vesselName = "Ship",
                spawnedAtChainSeam = true,
                pendingSpawnLifecycle = PendingSpawnLifecycle.StandardEnter,
                pendingSpawnFlags = new TrajectoryPlaybackFlags { recordingId = "b" },
            };
            s.Engine.ghostStates[0] = s.Old;
            s.Engine.ghostStates[1] = s.New;
            s.Engine.ResolveSeamHandoverPair = i => i == 1
                ? new GhostSeamPair { predecessorIndex = 0, predecessorSnapshot = s.A.GhostVisualSnapshot }
                : GhostSeamPair.Refused(GhostSeamRefusal.NoDirectPredecessor);
            s.Engine.ReplayHandedOverGhostOverrideForTesting = (i, t, st, ut) => { };
            if (predecessorEnded)
                s.Engine.MarkCompletionFiredForTesting(0);
            return s;
        }

        [Fact]
        public void HandOver_TheSameObjectChangesOwner_AndTheOldSlotIsEmpty()
        {
            Seam s = MakeSeam();
            Transform pivot = s.Old.cameraPivot, proxy = s.Old.horizonProxy;

            Assert.True(s.HandOver());

            Assert.Same(s.Ghost, s.New.ghost);
            Assert.Same(pivot, s.New.cameraPivot);
            Assert.Same(proxy, s.New.horizonProxy);
            Assert.Equal(0, s.New.partEventIndex);
            Assert.True(s.New.deferVisibilityUntilPlaybackSync);
            Assert.Equal(PendingSpawnLifecycle.StandardEnter, s.New.pendingSpawnLifecycle);
            Assert.Equal("b", s.New.pendingSpawnFlags.recordingId);
            // All three null: a destroy of the old slot cannot pull the camera or the object.
            Assert.Null(s.Old.ghost);
            Assert.Null(s.Old.cameraPivot);
            Assert.Null(s.Old.horizonProxy);
            Assert.Equal(0, s.Destroyed);
        }

        [Fact]
        public void HandOver_TheEmptySlotNamesTheStateThatTookItsGhost_ForTheWatch()
        {
            Seam s = MakeSeam();
            Assert.Same(s.Old, GhostPlaybackLogic.FollowSeamHandover(s.Old));

            Assert.True(s.HandOver());

            // The watch still on the ended piece reads the ghost where it went (todo
            // SEAM-HANDOVER-NEAR-WATCH); the successor is read as itself.
            Assert.Same(s.New, s.Old.seamGhostTakenBy);
            Assert.Same(s.New, GhostPlaybackLogic.FollowSeamHandover(s.Old));
            Assert.Same(s.New, GhostPlaybackLogic.FollowSeamHandover(s.New));
            Assert.Null(GhostPlaybackLogic.FollowSeamHandover(null));
        }

        [Fact]
        public void FollowSeamHandover_ReadsTheSlotItself_OnceTheTakerHasNoGhostOrTheSlotHasOne()
        {
            Seam s = MakeSeam();
            Assert.True(s.HandOver());

            // The successor's ghost gone (unloaded, destroyed): nothing to follow.
            s.New.ghost = null;
            Assert.Same(s.Old, GhostPlaybackLogic.FollowSeamHandover(s.Old));

            // The slot built again: its own ghost wins, and its clear drops the link.
            s.New.ghost = s.Ghost;
            s.Old.ghost = Uninitialized<GameObject>();
            Assert.Same(s.Old, GhostPlaybackLogic.FollowSeamHandover(s.Old));
            s.Old.ClearLoadedVisualReferences();
            Assert.Null(s.Old.seamGhostTakenBy);
            Assert.Same(s.Old, GhostPlaybackLogic.FollowSeamHandover(s.Old));
        }

        [Fact]
        public void HandOver_ReplayGetsTheSuccessorAndTheSeamClock()
        {
            Seam s = MakeSeam();
            IPlaybackTrajectory replayed = null;
            double at = 0.0;
            s.Engine.ReplayHandedOverGhostOverrideForTesting = (i, t, st, ut) => { replayed = t; at = ut; };
            Assert.True(s.HandOver(200.5));
            Assert.Same(s.B, replayed);
            Assert.Equal(200.5, at);
        }

        /// <summary>The ship that is handed over goes on where it was: its first frame in the next piece is not held at
        /// that piece's start (todo SEAM-FIRST-FRAME-HELD-BACK).</summary>
        [Fact]
        public void HandOver_TheFirstFrameIsDrawnAtThePresent_NotAtThePiecesStart()
        {
            Seam s = MakeSeam();
            s.Engine.ReplayHandedOverGhostOverrideForTesting =
                (i, t, st, ut) => GhostPlaybackLogic.ResetHandedOverNumbers(st);
            Assert.True(s.HandOver(200.0106));
            Assert.True(s.New.deferVisibilityUntilPlaybackSync);
            Assert.Equal(0, s.New.appearanceCount);
            Assert.Equal(200.0106, GhostPlaybackEngine.ResolveVisiblePlaybackUT(s.B, s.New, 200.0106), 6);
        }

        private static void AssertRefused(Seam s, GhostSeamRefusal expected)
        {
            Assert.Equal(expected, s.Engine.DecideSeamHandover(1, s.B, 200.02, out int _, out GhostPlaybackState _));
            Assert.False(s.HandOver());
            Assert.Null(s.New.ghost);
            Assert.Equal(0, s.Destroyed);
        }

        [Fact]
        public void SuccessorSlotRunsFirst_TheOldGhostIsStillPlaying_Built()
        {
            Seam s = MakeSeam(predecessorEnded: false);
            AssertRefused(s, GhostSeamRefusal.PredecessorStillPlaying);
            Assert.Same(s.Ghost, s.Old.ghost);
        }

        [Fact]
        public void NoResolver_Built()
        {
            Seam s = MakeSeam();
            s.Engine.ResolveSeamHandoverPair = null;
            AssertRefused(s, GhostSeamRefusal.NoResolver);
        }

        [Fact]
        public void AWarpStepOverSeveralSeams_ThePieceBeforeNeverHadAGhost_Built()
        {
            // c is reached in the frame that left a: b, its direct predecessor, was never drawn.
            Seam s = MakeSeam();
            s.Engine.ghostStates.Remove(1);
            s.Engine.ResolveSeamHandoverPair = i =>
                new GhostSeamPair { predecessorIndex = 1, predecessorSnapshot = s.B.GhostVisualSnapshot };
            Assert.Equal(GhostSeamRefusal.PredecessorNotBuilt,
                s.Engine.DecideSeamHandover(2, Piece("c", 2, 300.0, 400.0), 310.0, out int _, out GhostPlaybackState _));
            Assert.Same(s.Ghost, s.Old.ghost);
        }

        [Fact]
        public void TwoSeamsInTwoFrames_TheObjectGoesOn()
        {
            Seam s = MakeSeam();
            Assert.True(s.HandOver());
            s.New.SetDecoupleSnapshot(s.B.GhostVisualSnapshot);
            Recording c = Piece("c", 2, 300.0, 400.0);
            var third = new GhostPlaybackState { spawnedAtChainSeam = true };
            s.Engine.MarkCompletionFiredForTesting(1);
            s.Engine.ResolveSeamHandoverPair = i =>
                new GhostSeamPair { predecessorIndex = 1, predecessorSnapshot = s.B.GhostVisualSnapshot };
            Assert.True(s.Engine.TryHandOverSeamGhost(2, c, third, 300.02));
            Assert.Same(s.Ghost, third.ghost);
            Assert.Null(s.New.ghost);
        }

        [Fact]
        public void ClockGoesBackOverTheSeam_TheEarlierPieceIsBuilt_NotTakenFromTheLater()
        {
            Seam s = MakeSeam();
            Assert.True(s.HandOver());
            // The clock is in piece a again: its slot asks, as the successor of nothing.
            var again = new GhostPlaybackState { spawnedAtChainSeam = true };
            Assert.False(s.Engine.TryHandOverSeamGhost(0, s.A, again, 150.0));
            Assert.Null(again.ghost);
            Assert.Same(s.Ghost, s.New.ghost);
        }

        [Fact]
        public void PredecessorStates_ThatAreNotHandedOver()
        {
            Action<Action<Seam>, GhostSeamRefusal> check = (change, expected) =>
            {
                Seam s = MakeSeam();
                change(s);
                AssertRefused(s, expected);
            };
            check(s => s.Engine.ghostStates.Remove(0), GhostSeamRefusal.PredecessorNotBuilt);
            check(s => s.Old.ghost = null, GhostSeamRefusal.PredecessorNotBuilt);
            check(s => s.Old.SetDecoupleSnapshot(Snapshot()), GhostSeamRefusal.PredecessorSnapshotReplaced);
            check(s => s.Old.loopCycleIndex = 0, GhostSeamRefusal.PredecessorIsLoopCopy);
            check(s => s.Old.recordedEndCopy = true, GhostSeamRefusal.PredecessorIsLoopCopy);
            check(s => s.Old.endedCopyHeld = true, GhostSeamRefusal.PredecessorIsLoopCopy);
            check(s => s.Old.isBoundaryOverlapSecondary = true, GhostSeamRefusal.PredecessorIsLoopCopy);
            check(s => s.Engine.overlapGhosts[0] = new List<GhostPlaybackState> { new GhostPlaybackState() },
                GhostSeamRefusal.PredecessorIsLoopCopy);
            check(s => s.Old.explosionFired = true, GhostSeamRefusal.PredecessorExploded);
            check(s => s.Old.simplified = true, GhostSeamRefusal.PredecessorSimplified);
            check(s => s.Old.fidelityReduced = true, GhostSeamRefusal.PredecessorSimplified);
            check(s => s.Old.pauseHidden = true, GhostSeamRefusal.PredecessorSimplified);
        }

        [Fact]
        public void AFailureHalfway_DestroysTheObjectOnce_AndLeavesAnEmptySpawnToBuild()
        {
            Seam s = MakeSeam();
            s.Engine.ReplayHandedOverGhostOverrideForTesting = (i, t, st, ut) => throw new InvalidOperationException("halfway");

            Assert.False(s.HandOver());

            // Not double: the one object is destroyed and neither slot holds it.
            Assert.Equal(1, s.Destroyed);
            Assert.Same(s.Ghost, s.DestroyedGhosts[0]);
            Assert.Null(s.Old.ghost);
            Assert.Null(s.New.ghost);
            // Not lost: the spawn is as it was before the attempt, so the caller builds it now.
            Assert.Equal(PendingSpawnLifecycle.StandardEnter, s.New.pendingSpawnLifecycle);
            Assert.Equal("b", s.New.pendingSpawnFlags.recordingId);
            Assert.True(s.New.spawnedAtChainSeam);
            Assert.Null(s.New.pendingVisualBuild);
            Assert.Contains(logLines, l => l.Contains("[WARN][Engine]") && l.Contains("Seam hand-over of ghost #1")
                && l.Contains("halfway"));
        }

        [Fact]
        public void TheBuiltEntryEffect_GoesWithTheObject()
        {
            Seam s = MakeSeam();
            var glow = new ReentryFxInfo { lastIntensity = 0.5f };
            s.Old.reentryFxInfo = glow;
            Assert.True(s.HandOver());
            Assert.Same(glow, s.New.reentryFxInfo);
            Assert.Null(s.Old.reentryFxInfo);
        }

        /// <summary>Which ghosts are switched on, for the one engine step that asks and switches.</summary>
        private static class MeshSwitch
        {
            public static readonly List<GameObject> On = new List<GameObject>();
            public static int Switched;

            public static bool IsOn(GhostPlaybackState state) => On.Exists(g => ReferenceEquals(g, state.ghost));
            public static void TurnOn(GhostPlaybackState state) { Switched++; On.Add(state.ghost); }

            public static IEnumerable<CodeInstruction> Transpile(IEnumerable<CodeInstruction> instructions)
            {
                foreach (CodeInstruction instruction in instructions)
                {
                    var callee = instruction.operand as MethodInfo;
                    if (callee?.Name == "IsGhostMeshActive")
                        instruction.operand = AccessTools.Method(typeof(MeshSwitch), nameof(IsOn));
                    else if (callee?.Name == "ActivateGhostMesh")
                        instruction.operand = AccessTools.Method(typeof(MeshSwitch), nameof(TurnOn));
                    yield return instruction;
                }
            }
        }

        /// <summary>A zone or a warp switches a built ghost off and keeps it, so the seam hands over
        /// an object that is off. The next piece must come on in the frame a fresh build does (which
        /// is off until then too), with the same one restore of its engines and sounds.</summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AnOldGhostSwitchedOffByZoneOrWarp_ComesOnLikeAFreshBuild(bool warpSilencedIt)
        {
            MethodInfo activate = AccessTools.Method(typeof(GhostPlaybackEngine), "ActivateGhostVisualsIfNeeded");
            const string owner = "parsek.tests.seam-hidden-ghost";
            var harmony = new Harmony(owner);
            MeshSwitch.On.Clear();
            MeshSwitch.Switched = 0;
            harmony.Patch(activate, transpiler: new HarmonyMethod(typeof(MeshSwitch), nameof(MeshSwitch.Transpile)));
            try
            {
                Seam s = MakeSeam();
                s.Old.deferVisibilityUntilPlaybackSync = false;
                s.Old.hadVisibleRenderersLastFrame = false;
                s.Old.appearanceCount = 3;
                s.Old.visualFxSuppressed = s.Old.rcsSuppressed = s.Old.audioMuted = warpSilencedIt;
                s.Engine.ReplayHandedOverGhostOverrideForTesting =
                    (i, t, st, ut) => GhostPlaybackLogic.ResetHandedOverNumbers(st);

                Assert.True(s.HandOver());

                // What TryPopulateGhostVisuals leaves of a fresh build: off, and due to be shown.
                var fresh = new GhostPlaybackState
                {
                    ghost = Uninitialized<GameObject>(),
                    spawnedAtChainSeam = true,
                    deferVisibilityUntilPlaybackSync = true,
                };
                Assert.Same(s.Ghost, s.New.ghost);
                Assert.Equal(fresh.deferVisibilityUntilPlaybackSync, s.New.deferVisibilityUntilPlaybackSync);
                Assert.Equal(fresh.hadVisibleRenderersLastFrame, s.New.hadVisibleRenderersLastFrame);
                Assert.Equal(fresh.appearanceCount, s.New.appearanceCount);
                Assert.Equal(fresh.pauseHidden, s.New.pauseHidden);

                foreach (GhostPlaybackState state in new[] { s.New, fresh })
                {
                    MeshSwitch.Switched = 0;
                    Assert.False(GhostPlaybackEngine.ShouldHoldInitialActivationHiddenThisFrame(
                        s.B, state, 200.02, out string _));
                    bool restored = (bool)activate.Invoke(null, new object[] { state });
                    Assert.True(MeshSwitch.IsOn(state));
                    Assert.Equal(1, MeshSwitch.Switched);
                    Assert.True(GhostPlaybackEngine.ShouldRestoreDeferredRuntimeFxState(restored, suppressVisualFx: false));
                    // The frame after it: on, and nothing to do.
                    Assert.False((bool)activate.Invoke(null, new object[] { state }));
                    Assert.Equal(1, MeshSwitch.Switched);
                }
            }
            finally { harmony.UnpatchAll(owner); }
        }

        /// <summary>The frame of slot 1 ends where its spawn is done and its zone is asked for.</summary>
        private sealed class StopAfterSpawn : IGhostPositioner
        {
            public ZoneRenderingResult ApplyZoneRendering(int index, GhostPlaybackState state, IPlaybackTrajectory traj, double distance, double playbackUT, int protectedIndex)
                => throw new OperationCanceledException();
            public void InterpolateAndPosition(int index, IPlaybackTrajectory traj, GhostPlaybackState state, double ut, bool suppressFx) { }
            public void InterpolateAndPositionRelative(int index, IPlaybackTrajectory traj, GhostPlaybackState state, double ut, bool suppressFx, RelativeSectionPlaybackTarget target) { }
            public bool TryPositionFromBodyFixedPrimary(int index, IPlaybackTrajectory traj, GhostPlaybackState state, double playbackUT, RelativeSectionPlaybackTarget target, out double a, out double b) { a = b = double.NaN; return false; }
            public void PositionAtPoint(int index, IPlaybackTrajectory traj, GhostPlaybackState state, TrajectoryPoint point) { }
            public void PositionAtSurface(int index, IPlaybackTrajectory traj, GhostPlaybackState state) { }
            public void PositionFromOrbit(int index, IPlaybackTrajectory traj, GhostPlaybackState state, double ut) { }
            public void PositionLoop(int index, IPlaybackTrajectory traj, GhostPlaybackState state, double ut, bool suppressFx) { }
            public bool TryResolveExplosionAnchorPosition(int index, IPlaybackTrajectory traj, GhostPlaybackState state, out Vector3 world) { world = default(Vector3); return false; }
        }

        /// <summary>The loop's own order in the seam frame, nothing planted: slot 0 finds its end,
        /// slot 1 spawns and takes the ghost, and the step after the events frees slot 0.</summary>
        [UnityEntryFact]
        public void TheLoopItself_EndsThePieceHandsTheGhostOver_AndFreesTheOldSlot() => RunTheLoopOverTheSeam(1f);

        /// <summary>The same frame at 100x, where only the near-ghost rule keeps the ship drawn
        /// (todo REENTRY-FIRE-300M-REACH): it must keep the ended piece for that frame, or its end
        /// is put off and the next piece is built again, and take the next piece in.</summary>
        [UnityEntryFact]
        public void TheLoopItself_At100x_ANearShipIsHandedOverToo() => RunTheLoopOverTheSeam(100f);

        private static bool Place100m(
            int i, IPlaybackTrajectory traj, GhostPlaybackState state, double ut, out Vector3d place)
        {
            place = new Vector3d(100.0, 0.0, 0.0);
            return true;
        }

        private static FrameContext RunTheNearRuleOverTheSeam(
            GhostPlaybackEngine engine, List<IPlaybackTrajectory> trajs, float warp)
        {
            var ctx = new FrameContext { currentUT = 198.02, warpRate = warp, protectedIndex = -1, protectedLoopCycleIndex = -1 };
            engine.UpdateNearWarpKeep(trajs, new TrajectoryPlaybackFlags[2], ctx);
            ctx.currentUT = 200.02;
            engine.UpdateNearWarpKeep(trajs, new TrajectoryPlaybackFlags[2], ctx);
            return ctx;
        }

        /// <summary>The near rule's half of the frame above, on every host: both pieces are kept in
        /// the seam frame and the ship counts once.</summary>
        [Fact]
        public void At100x_TheNearRuleKeepsBothPiecesInTheSeamFrame_AndCountsOneShip()
        {
            Seam s = MakeSeam(predecessorEnded: false);
            s.Engine.ResolvePlaybackPlace = Place100m;
            Assert.True(GhostPlaybackLogic.ShouldSuppressGhostsInView(false, 100f));
            RunTheNearRuleOverTheSeam(s.Engine, new List<IPlaybackTrajectory> { s.A, s.B }, 100f);
            Assert.True(s.Engine.IsNearWarpKept(0));
            Assert.True(s.Engine.IsNearWarpKept(1));
            Assert.Contains(logLines, l => l.Contains("near ghosts at warp: near=1 "));
            Assert.DoesNotContain(logLines, l => l.Contains("near ghosts at warp: near=2 "));
        }

        private void RunTheLoopOverTheSeam(float warp)
        {
            Seam s = MakeSeam(predecessorEnded: false);
            var engine = new GhostPlaybackEngine(new StopAfterSpawn())
            {
                DestroyGhostResourcesOverrideForTesting = s.Engine.DestroyGhostResourcesOverrideForTesting,
                ResolveSeamHandoverPair = s.Engine.ResolveSeamHandoverPair,
                ReplayHandedOverGhostOverrideForTesting = (i, t, st, ut) => { },
                ResolveChainNextIndex = i => i == 0 ? 1 : -1,
                IsGhostHeld = i => false,
                ResolvePlaybackDistanceOverride = (i, t, st, ut) => 100.0,
                ResolvePlaybackActiveVesselDistanceOverride = (i, t, st, ut) => 100.0,
                ResolvePlaybackPlace = Place100m,
            };
            engine.ghostStates[0] = s.Old;
            var trajs = new List<IPlaybackTrajectory> { s.A, s.B };
            bool hides = GhostPlaybackLogic.ShouldSuppressGhostsInView(false, warp);
            FrameContext ctx = RunTheNearRuleOverTheSeam(engine, trajs, warp);
            int processed = 0;

            engine.UpdatePlaybackEntry(0, s.A, new TrajectoryPlaybackFlags { recordingId = "a", chainEndUT = 300.0 },
                trajs, ctx, suppressGhosts: hides, suppressVisualFx: true, ref processed);
            Assert.Same(s.Ghost, engine.ghostStates[0].ghost);
            Assert.Throws<OperationCanceledException>(() => engine.UpdatePlaybackEntry(1, s.B,
                new TrajectoryPlaybackFlags { recordingId = "b", chainEndUT = 300.0, isChainSeamSuccessor = true },
                trajs, ctx, suppressGhosts: hides, suppressVisualFx: true, ref processed));

            Assert.Contains(logLines, l => l.Contains("Ghost seam #0->#1") && l.Contains("handed over"));
            Assert.Same(s.Ghost, engine.ghostStates[1].ghost);
            Assert.Null(s.Old.ghost);

            engine.ghostStates[1].deferVisibilityUntilPlaybackSync = false; // what drawing it does
            engine.RunStalePastEndCleanupsAfterCompletionDelivery(200.02);
            Assert.False(engine.HasGhost(0));
            Assert.Same(s.Ghost, engine.ghostStates[1].ghost);
            Assert.DoesNotContain(s.Ghost, s.DestroyedGhosts);
        }

        [Fact]
        public void SeamLine_NamesTheReasonAndTheCost()
        {
            Assert.Equal("Ghost seam #304->#305 rec=39ea3a0e \"Lander\": handed over ms=1.25 decideMs=0.02 parts=60",
                GhostPlaybackEngine.FormatSeamSpawnLine(304, 305, "39ea3a0e", "Lander", GhostSeamRefusal.None, 1.25, 0.02, 60));
            Assert.Equal("Ghost seam #-1->#2 rec=b \"?\": built, reason=time-gap ms=40.00 decideMs=0.10 parts=4",
                GhostPlaybackEngine.FormatSeamSpawnLine(-1, 2, "b", null, GhostSeamRefusal.TimeGap, 40.0, 0.1, 4));
        }

        /// <summary>The wiring headless cells cannot run: the attempt stands before the build and
        /// only at a chain seam, a handed-over ghost skips the hide of a fresh one, and the host
        /// compares before the engine runs.</summary>
        [Fact]
        public void Wiring()
        {
            string root = OptimizerRepeatPassSweepTests.RepoRoot();
            Func<string, string> read = f => SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(Path.Combine(root, "Source", "Parsek", f))).Replace("\r\n", "\n");
            string visuals = read("Ghost/GhostPlaybackEngine.GhostVisuals.cs");
            int attempt = visuals.IndexOf("if (forceImmediateBuild && state.spawnedAtChainSeam && state.pendingVisualBuild == null\n"
                + "                && TryHandOverSeamGhost(index, traj, state, playbackUT))", StringComparison.Ordinal);
            int build = visuals.IndexOf("TryBeginTimelineGhostBuild(", StringComparison.Ordinal);
            Assert.True(attempt > 0 && build > attempt);
            Assert.Contains("if (buildType != HeaviestSpawnBuildType.SeamHandover)\n"
                + "                PrimeLoadedGhostForPlaybackUT(index, traj, state, playbackUT);", visuals);
            // The loop reset's servo step writes the rest pose's number, so the built one comes after.
            string reset = read("Ghost/GhostPlaybackLogic.SeamHandover.cs");
            int baselines = reset.IndexOf("ReapplySpawnTimeModuleBaselinesForLoopCycle(state, traj);", StringComparison.Ordinal);
            int servos = reset.IndexOf("\n            RestoreBuiltServoValues(state);", StringComparison.Ordinal);
            Assert.True(baselines > 0 && servos > baselines);
            Assert.Contains("\n            StopThrustersLeftOff(state);", reset);
            string host = read("Controllers/ParsekFlightPlaybackHost.cs");
            int ahead = host.IndexOf("CompareSeamSnapshotsAhead(committed, RecordingStore.StateVersion);", StringComparison.Ordinal);
            int run = host.IndexOf("host.engine.UpdatePlayback(cachedTrajectories, rowFlags, ctx);", StringComparison.Ordinal);
            Assert.True(ahead > 0 && run > ahead);
            Assert.Contains("engine.ResolveSeamHandoverPair = idx => PlaybackHost.ResolveSeamHandoverPair(idx);",
                read("Controllers/ParsekFlight.cs"));
        }
    }
}
