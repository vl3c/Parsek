using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.Serialization;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Owner ruling 2026-12-19: when the watched vessel drops a piece with no controller, the
    /// camera stays on the vessel being watched. In the owner's Duna rewatch (Steam play test
    /// 2026-12-19, tree f1cb151f, "Duna 4 - CL Test 1") the lander's root part sat on the
    /// science module behind a pre-attached docking port, so the undock left the WATCHED
    /// recording (1b7b7f6d, a ParentContinues JointBreak / UNDOCK) as the 7-part science
    /// module while the 55-part lander with the cabin (3501157630) and the octo probe core
    /// (98638078) became the child 1203a855, and the camera stayed on the science module.
    /// These cells pin <see cref="GhostPlaybackLogic.FindControlCarrierAtContinuingSplit"/>, the
    /// warp hide's carrier exemption and the watch controller's wiring.
    /// </summary>
    [Collection("Sequential")]
    public class WatchControlSplitTests : IDisposable
    {
        private const string TreeId = "f1cb151f66f548f0aeb3717cecce59c9";
        private const string ParentId = "1b7b7f6dad2d4c1fb203952e6bdf12be";
        private const string ChildId = "1203a85538b5477dbad4deb986d1908a";
        private const string BpId = "40a133018166430b8e384d4c08a67f2f";
        private const double SplitUT = 111942653.877;
        private const uint CabinPid = 3501157630u;
        private const uint OctoPid = 98638078u;
        private const string ParentGuid = "b4054b4d000000000000000000000001";
        private const string ChildGuid = "31dc4949000000000000000000000002";

        private readonly List<string> logLines = new List<string>();

        public WatchControlSplitTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            RecordingStore.ResetForTesting();
            ParsekScenario.SetInstanceForTesting(null);
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            RecordingStore.ResetForTesting();
            ParsekScenario.SetInstanceForTesting(null);
        }

        private static ControllerInfo Ctrl(string type, string part, uint pid)
        {
            return new ControllerInfo { type = type, partName = part, partPersistentId = pid };
        }

        private static List<ControllerInfo> LanderControllers()
        {
            return new List<ControllerInfo>
            {
                Ctrl("CrewedPod", "landerCabinSmall", CabinPid),
                Ctrl("ProbeCore", "probeCoreOcto2.v2", OctoPid),
            };
        }

        private static Recording Rec(string id, double start, double end, List<ControllerInfo> controllers,
            bool debris = false, string guid = null, string childBpId = null, string treeId = TreeId)
        {
            return new Recording
            {
                RecordingId = id,
                VesselName = "V_" + id,
                TreeId = treeId,
                RecordedVesselGuid = guid,
                IsDebris = debris,
                Controllers = controllers,
                ChildBranchPointId = childBpId,
                ExplicitStartUT = start,
                ExplicitEndUT = end,
                Points = new List<TrajectoryPoint>
                {
                    new TrajectoryPoint { ut = start },
                    new TrajectoryPoint { ut = end },
                },
            };
        }

        private static BranchPoint Split(string id, double ut, string parent, BranchPointType type,
            bool parentContinues, params string[] children)
        {
            var bp = new BranchPoint
            {
                Id = id,
                UT = ut,
                Type = type,
                ParentContinues = parentContinues,
                SplitCause = type == BranchPointType.JointBreak ? "UNDOCK" : null,
                ParentRecordingIds = new List<string> { parent },
            };
            bp.ChildRecordingIds.AddRange(children);
            return bp;
        }

        private static RecordingTree Tree(List<Recording> recs, params BranchPoint[] bps)
        {
            var tree = new RecordingTree { Id = TreeId, BranchPoints = new List<BranchPoint>(bps) };
            foreach (Recording r in recs)
                tree.Recordings[r.RecordingId] = r;
            return tree;
        }

        // The Duna case as recorded: #503 1b7b7f6d (cabin + octo at its start) flies on past the
        // UNDOCK at 111942653.877 with the science module only; #504 1203a855 took both.
        private static List<Recording> DunaCase(out List<RecordingTree> trees, List<ControllerInfo> parentControllers = null)
        {
            var recs = new List<Recording>
            {
                Rec(ParentId, 111942598.42, 111945857.10, parentControllers ?? LanderControllers(), guid: ParentGuid),
                Rec(ChildId, SplitUT, 111942700.0, LanderControllers(), guid: ChildGuid),
            };
            trees = new List<RecordingTree>
            {
                Tree(recs, Split(BpId, SplitUT, ParentId, BranchPointType.JointBreak, true, ChildId)),
            };
            return recs;
        }

        private static GhostPlaybackLogic.WatchControlSplitDecision Ask(
            List<Recording> recs, List<RecordingTree> trees, int watched, double from, double to,
            Func<int, bool> active = null, List<RecordingSupersedeRelation> supersedes = null)
        {
            return GhostPlaybackLogic.FindControlCarrierAtContinuingSplit(
                recs[watched], from, to, recs, trees, active ?? (_ => true), supersedes);
        }

        // catches: the Duna bug itself (the watch stays on the science module).
        [Fact]
        public void Duna_ControlLeavesTheParent_MovesToTheLander()
        {
            var recs = DunaCase(out var trees);
            var d = Ask(recs, trees, 0, SplitUT - 0.02, SplitUT + 0.02);
            Assert.Equal(GhostPlaybackLogic.ControlSplitMoved, d.Reason);
            Assert.Equal(1, d.TargetIndex);
            Assert.Equal(1, d.CarrierIndex);
            Assert.Equal(BpId, d.BranchPointId);
            Assert.Equal(ChildGuid, d.CarrierGuid);
            Assert.Equal("landerCabinSmall:3501157630,probeCoreOcto2.v2:98638078", d.Carried);
        }

        // catches: a lander undocking from the mothership (Mk2Pod stays) moving the camera.
        [Fact]
        public void ParentKeepsAController_NoMove()
        {
            var parentCtrls = LanderControllers();
            parentCtrls.Add(Ctrl("CrewedPod", "Mark2Cockpit", 777u));
            var recs = DunaCase(out var trees, parentCtrls);
            var d = Ask(recs, trees, 0, SplitUT - 1, SplitUT + 1);
            Assert.Equal(GhostPlaybackLogic.ControlSplitParentKeepsControl, d.Reason);
            Assert.Equal(-1, d.TargetIndex);
        }

        // catches: a plain debris drop moving the camera.
        [Fact]
        public void DebrisChildWithNoControllers_NoMove()
        {
            var recs = new List<Recording>
            {
                Rec(ParentId, 0, 1000, LanderControllers()),
                Rec("debris", 500, 600, new List<ControllerInfo>(), debris: true),
            };
            var trees = new List<RecordingTree>
            {
                Tree(recs, Split("bp_d", 500, ParentId, BranchPointType.JointBreak, true, "debris")),
            };
            var d = Ask(recs, trees, 0, 499, 501);
            Assert.Equal(GhostPlaybackLogic.ControlSplitParentKeepsControl, d.Reason);
            Assert.Equal(-1, d.TargetIndex);
        }

        // catches: a split asked again once the clock is past it, or before the clock reaches it.
        [Theory]
        [InlineData(SplitUT - 10, SplitUT - 0.001)]
        [InlineData(SplitUT, SplitUT + 10)]          // fromUT == bp.UT: already asked
        [InlineData(SplitUT + 1, SplitUT + 2)]
        [InlineData(SplitUT + 1, SplitUT + 1)]       // no time passed
        public void WindowNotCrossingTheSplit_NoMove(double from, double to)
        {
            var recs = DunaCase(out var trees);
            var d = Ask(recs, trees, 0, from, to);
            Assert.Equal(GhostPlaybackLogic.ControlSplitNoneCrossed, d.Reason);
            Assert.Equal(-1, d.TargetIndex);
        }

        [Fact]
        public void WarpStepCrossingTheSplit_StillMoves()
        {
            var recs = DunaCase(out var trees);
            var d = Ask(recs, trees, 0, SplitUT - 40, SplitUT + 30);
            Assert.True(d.IsMove);
            Assert.Equal(1, d.TargetIndex);
        }

        [Fact]
        public void ControllersUnknown_NoMove()
        {
            var recs = DunaCase(out var trees);
            recs[0].Controllers = null;
            var d = Ask(recs, trees, 0, SplitUT - 1, SplitUT + 1);
            Assert.Equal(GhostPlaybackLogic.ControlSplitControllersUnknown, d.Reason);
            Assert.Equal(-1, d.TargetIndex);
        }

        // catches: the start-of-recording capture read as the controllers at every split.
        [Fact]
        public void TwoSplits_EarlierCarriesOneAway_SecondTakesTheLast()
        {
            var recs = new List<Recording>
            {
                Rec(ParentId, 0, 1000, LanderControllers()),
                Rec("probe", 300, 900, new List<ControllerInfo> { Ctrl("ProbeCore", "probeCoreOcto2.v2", OctoPid) }),
                Rec("cabin", 600, 900, new List<ControllerInfo> { Ctrl("CrewedPod", "landerCabinSmall", CabinPid) }),
            };
            var trees = new List<RecordingTree>
            {
                Tree(recs,
                    Split("bp1", 300, ParentId, BranchPointType.JointBreak, true, "probe"),
                    Split("bp2", 600, ParentId, BranchPointType.JointBreak, true, "cabin")),
            };
            var first = Ask(recs, trees, 0, 299, 301);
            Assert.Equal(GhostPlaybackLogic.ControlSplitParentKeepsControl, first.Reason);
            var second = Ask(recs, trees, 0, 599, 601);
            Assert.True(second.IsMove);
            Assert.Equal(2, second.TargetIndex);
            Assert.Equal("landerCabinSmall:3501157630", second.Carried);

            // One warp step over both: the first split keeps control, the second moves.
            var both = Ask(recs, trees, 0, 100, 700);
            Assert.True(both.IsMove);
            Assert.Equal("bp2", both.BranchPointId);
        }

        // A later chain piece inherits the head's start capture; a split of the head counts.
        [Fact]
        public void ChainPiece_SplitOfAnEarlierPieceCountsAgainstItsControllers()
        {
            var head = Rec(ParentId, 0, 400, LanderControllers());
            head.ChainId = "chain"; head.ChainIndex = 0;
            var tail = Rec("tail", 400, 1000, LanderControllers());
            tail.ChainId = "chain"; tail.ChainIndex = 1;
            var recs = new List<Recording>
            {
                head, tail,
                Rec("probe", 300, 900, new List<ControllerInfo> { Ctrl("ProbeCore", "probeCoreOcto2.v2", OctoPid) }),
                Rec("cabin", 600, 900, new List<ControllerInfo> { Ctrl("CrewedPod", "landerCabinSmall", CabinPid) }),
            };
            var trees = new List<RecordingTree>
            {
                Tree(recs,
                    Split("bp1", 300, ParentId, BranchPointType.JointBreak, true, "probe"),
                    Split("bp2", 600, "tail", BranchPointType.JointBreak, true, "cabin")),
            };
            var d = Ask(recs, trees, 1, 599, 601);
            Assert.True(d.IsMove);
            Assert.Equal(3, d.TargetIndex);
        }

        [Fact]
        public void TwoCarriers_TheCrewedOneWins_TwoCrewedIsAmbiguous()
        {
            var recs = new List<Recording>
            {
                Rec(ParentId, 0, 1000, LanderControllers()),
                Rec("probe", 500, 900, new List<ControllerInfo> { Ctrl("ProbeCore", "probeCoreOcto2.v2", OctoPid) }),
                Rec("cabin", 500, 900, new List<ControllerInfo> { Ctrl("CrewedPod", "landerCabinSmall", CabinPid) }),
            };
            var trees = new List<RecordingTree>
            {
                Tree(recs, Split("bp", 500, ParentId, BranchPointType.Breakup, true, "probe", "cabin")),
            };
            var d = Ask(recs, trees, 0, 499, 501);
            Assert.True(d.IsMove);
            Assert.Equal(2, d.TargetIndex);

            recs[1].Controllers = new List<ControllerInfo> { Ctrl("CrewedPod", "probeCoreOcto2.v2", OctoPid) };
            d = Ask(recs, trees, 0, 499, 501);
            Assert.Equal(GhostPlaybackLogic.ControlSplitAmbiguousCarrier, d.Reason);
            Assert.Equal(-1, d.TargetIndex);
        }

        // A debris child never takes the camera, even holding the last controller.
        [Fact]
        public void OnlyDebrisTakesTheControllers_NoCarrier()
        {
            var recs = DunaCase(out var trees);
            recs[1].IsDebris = true;
            var d = Ask(recs, trees, 0, SplitUT - 1, SplitUT + 1);
            Assert.Equal(GhostPlaybackLogic.ControlSplitNoCarrier, d.Reason);
            Assert.Equal(-1, d.TargetIndex);
        }

        [Fact]
        public void CarrierGhostNotBuilt_IsPendingWithTheCarrier()
        {
            var recs = DunaCase(out var trees);
            var d = Ask(recs, trees, 0, SplitUT - 1, SplitUT + 1, active: i => i == 0);
            Assert.Equal(GhostPlaybackLogic.ControlSplitCarrierNoGhost, d.Reason);
            Assert.True(d.IsPending);
            Assert.Equal(-1, d.TargetIndex);
            Assert.Equal(1, d.CarrierIndex);
        }

        [Fact]
        public void CarrierSupersededByAReFlyFork_ResolvesToTheFork()
        {
            var recs = DunaCase(out var trees);
            recs.Add(Rec("fork", SplitUT, 111943000.0, LanderControllers(), guid: ChildGuid));
            var supersedes = new List<RecordingSupersedeRelation>
            {
                new RecordingSupersedeRelation { RelationId = "rsr_1", OldRecordingId = ChildId, NewRecordingId = "fork", UT = 1 },
            };
            var d = Ask(recs, trees, 0, SplitUT - 1, SplitUT + 1, active: i => i != 1, supersedes: supersedes);
            Assert.True(d.IsMove);
            Assert.Equal(2, d.TargetIndex);
        }

        // A closing split (the parent ends) is FindNextWatchTarget's question, never this one's.
        [Fact]
        public void ClosingSplit_IsNotAskedHere()
        {
            var recs = DunaCase(out var trees);
            trees[0].BranchPoints[0].ParentContinues = false;
            var d = Ask(recs, trees, 0, SplitUT - 1, SplitUT + 1);
            Assert.Equal(GhostPlaybackLogic.ControlSplitNoneCrossed, d.Reason);
        }

        // The nine ParentContinues splits of the Duna tree, each asked from its parent: only the
        // surface undock 111942653.88 moves. Parent controllers and the debris / lander children
        // are modelled on the save's (section 1 of the camera-debris analysis); pids other than
        // the lander's two are stand-ins.
        [Fact]
        public void DunaTree_NineContinuingSplits_OnlyTheSurfaceUndockMoves()
        {
            const uint Mk2 = 900001u;
            const uint LanderCabin2 = 900002u;
            const uint LanderOcto2 = 900003u;
            var mothership = new Func<List<ControllerInfo>>(() => new List<ControllerInfo> { Ctrl("CrewedPod", "Mark2Cockpit", Mk2) });
            var empty = new List<ControllerInfo>();
            var recs = new List<Recording>
            {
                Rec("0c7af9b6", 85487700, 85488500, mothership()),
                Rec("deb1", 85487803.27, 85487900, empty, debris: true),
                Rec("deb1b", 85487803.27, 85487900, empty, debris: true),
                Rec("deb2", 85487979.91, 85488100, empty, debris: true),
                Rec("f5f5da56", 111939800, 111940000, mothership()),
                Rec("deb3", 111939844.35, 111939900, empty, debris: true),
                Rec("abf55099", 111940900, 111941100, new List<ControllerInfo>
                {
                    Ctrl("CrewedPod", "Mark2Cockpit", Mk2),
                    Ctrl("CrewedPod", "landerCabinSmall", CabinPid),
                    Ctrl("ProbeCore", "probeCoreOcto2.v2", OctoPid),
                }),
                Rec("e4163ee2", 111940987.66, 111941500, LanderControllers()),
                Rec("8c5443f7", 111942400, 111942500, mothership()),
                Rec("deb4", 111942444.40, 111942500, empty, debris: true),
                Rec(ParentId, 111942598.42, 111945857.10, LanderControllers(), guid: ParentGuid),
                Rec(ChildId, SplitUT, 111942700.0, LanderControllers(), guid: ChildGuid),
                Rec("369388ea", 111948300, 111948500, new List<ControllerInfo>
                {
                    Ctrl("CrewedPod", "Mark2Cockpit", Mk2),
                    Ctrl("CrewedPod", "landerCabinSmall", LanderCabin2),
                    Ctrl("ProbeCore", "probeCoreOcto2.v2", LanderOcto2),
                }),
                Rec("d53dae04", 111948398.76, 111948600, new List<ControllerInfo>
                {
                    Ctrl("CrewedPod", "landerCabinSmall", LanderCabin2),
                    Ctrl("ProbeCore", "probeCoreOcto2.v2", LanderOcto2),
                }),
                Rec("966ee34d", 149655000, 149655200, mothership()),
                Rec("deb5", 149655087.62, 149655200, empty, debris: true),
                Rec("1c38d2fd", 149655500, 149655700, mothership()),
                Rec("deb6", 149655555.90, 149655700, empty, debris: true),
            };
            var splits = new[]
            {
                Split("s1", 85487803.27, "0c7af9b6", BranchPointType.JointBreak, true, "deb1", "deb1b"),
                Split("s2", 85487979.91, "0c7af9b6", BranchPointType.JointBreak, true, "deb2"),
                Split("s3", 111939844.35, "f5f5da56", BranchPointType.JointBreak, true, "deb3"),
                Split("s4", 111940987.66, "abf55099", BranchPointType.JointBreak, true, "e4163ee2"),
                Split("s5", 111942444.40, "8c5443f7", BranchPointType.JointBreak, true, "deb4"),
                Split(BpId, SplitUT, ParentId, BranchPointType.JointBreak, true, ChildId),
                Split("s7", 111948398.76, "369388ea", BranchPointType.JointBreak, true, "d53dae04"),
                Split("s8", 149655087.62, "966ee34d", BranchPointType.JointBreak, true, "deb5"),
                Split("s9", 149655555.90, "1c38d2fd", BranchPointType.JointBreak, true, "deb6"),
            };
            var trees = new List<RecordingTree> { Tree(recs, splits) };

            var moved = new List<string>();
            foreach (BranchPoint bp in splits)
            {
                int parentIdx = recs.FindIndex(r => r.RecordingId == bp.ParentRecordingIds[0]);
                var d = Ask(recs, trees, parentIdx, bp.UT - 0.05, bp.UT + 0.05);
                if (d.IsMove)
                    moved.Add(bp.Id + "->" + recs[d.TargetIndex].RecordingId);
            }
            Assert.Equal(new List<string> { BpId + "->" + ChildId }, moved);
        }

        // C: the warp hide keeps the carrier built from 120 s before the split while it flies.
        [Fact]
        public void WarpCarrier_DueWithinTheLead_AndWhileTheCarrierFlies()
        {
            var recs = DunaCase(out var trees);
            Func<double, int> at = ut => GhostPlaybackLogic.FindControlSplitCarrierForWarp(
                recs[0], ut, GhostPlaybackLogic.WatchSuccessorWarpLeadSeconds, recs, trees, null);
            Assert.Equal(-1, at(SplitUT - 121));
            Assert.Equal(1, at(SplitUT - 119));
            Assert.Equal(1, at(SplitUT + 10));
            Assert.Equal(-1, at(111942700.0 + 1));   // the carrier's recording ended

            recs[0].Controllers.Add(Ctrl("CrewedPod", "Mark2Cockpit", 777u));
            Assert.Equal(-1, at(SplitUT - 10));     // parent keeps control: no carrier
        }

        [Fact]
        public void Policy_ExemptsTheCarrierFromTheWarpHide()
        {
            var recs = DunaCase(out var trees);
            RecordingStore.AddCommittedTreeForTesting(trees[0]);
            foreach (Recording r in recs)
                RecordingStore.AddCommittedInternal(r);
            var engine = new GhostPlaybackEngine(null);
            var host = (ParsekFlight)FormatterServices.GetUninitializedObject(typeof(ParsekFlight));
            var policy = new ParsekPlaybackPolicy(engine, host) { WatchedRecordingIndexOverrideForTesting = () => 0 };

            Assert.True(engine.IsWatchSuccessorWarpExemptSlot(1, 0, SplitUT - 60));
            Assert.False(engine.IsWatchSuccessorWarpExemptSlot(1, 0, SplitUT - 600));
            Assert.Contains(logLines, l => l.Contains("[Policy]")
                && l.Contains("Control split carrier for the warp hide: watched=#0 id=" + ParentId + " carrier=#1"));
        }

        // The follow stands down for a looped recording or a running Profile jump, so the carrier
        // is not the watch's next ship and keeps the ordinary warp hide.
        [Fact]
        public void Policy_NoCarrierExemption_WhenTheFollowStandsDown()
        {
            var recs = DunaCase(out var trees);
            RecordingStore.AddCommittedTreeForTesting(trees[0]);
            foreach (Recording r in recs)
                RecordingStore.AddCommittedInternal(r);
            var engine = new GhostPlaybackEngine(null);
            var host = (ParsekFlight)FormatterServices.GetUninitializedObject(typeof(ParsekFlight));
            var policy = new ParsekPlaybackPolicy(engine, host) { WatchedRecordingIndexOverrideForTesting = () => 0 };

            recs[0].LoopPlayback = true;
            Assert.Equal(-1, policy.ResolveControlSplitCarrierForWarp(0, SplitUT - 60));
            recs[0].LoopPlayback = false;
            Assert.Equal(1, policy.ResolveControlSplitCarrierForWarp(0, SplitUT - 59));

            bool prevFollow = RewatchSession.followActive;
            try
            {
                RewatchSession.followActive = true;
                Assert.Equal(-1, policy.ResolveControlSplitCarrierForWarp(0, SplitUT - 58));
            }
            finally
            {
                RewatchSession.followActive = prevFollow;
            }
        }

        // ---- the watch controller's wiring ----

        private sealed class ControllerRig : IDisposable
        {
            internal readonly WatchModeController Watch;
            internal readonly GhostPlaybackEngine Engine;
            internal readonly List<int> Transfers = new List<int>();
            internal double UT;
            internal float Real;
            private readonly Func<double> prevUT;
            private readonly Func<float> prevReal;

            internal ControllerRig(List<Recording> recs, List<RecordingTree> trees, int watched)
            {
                RecordingStore.AddCommittedTreeForTesting(trees[0]);
                foreach (Recording r in recs)
                    RecordingStore.AddCommittedInternal(r);
                var host = (ParsekFlight)FormatterServices.GetUninitializedObject(typeof(ParsekFlight));
                Engine = new GhostPlaybackEngine(null);
                typeof(ParsekFlight).GetField("engine", BindingFlags.Instance | BindingFlags.NonPublic)
                    .SetValue(host, Engine);
                Watch = new WatchModeController(host);
                Set("watchedRecordingIndex", watched);
                Set("watchedRecordingId", recs[watched].RecordingId);
                Set("watchedIdentityGuid", recs[watched].RecordedVesselGuid);
                Engine.ghostStates[watched] = new GhostPlaybackState();
                Watch.ControlSplitTransferForTesting = idx =>
                {
                    Transfers.Add(idx);
                    Set("watchedRecordingIndex", idx);
                    Set("watchedRecordingId", RecordingStore.CommittedRecordings[idx].RecordingId);
                    return true;
                };
                prevUT = WatchModeController.CurrentUTNow;
                prevReal = WatchModeController.RealtimeNow;
                WatchModeController.CurrentUTNow = () => UT;
                WatchModeController.RealtimeNow = () => Real;
            }

            internal void Set(string field, object value)
            {
                typeof(WatchModeController).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)
                    .SetValue(Watch, value);
            }

            internal bool Frame(double ut, float real)
            {
                UT = ut;
                Real = real;
                return Watch.TryFollowControlAtContinuingSplit();
            }

            public void Dispose()
            {
                WatchModeController.CurrentUTNow = prevUT;
                WatchModeController.RealtimeNow = prevReal;
            }
        }

        [Fact]
        public void Controller_MovesOnceAtTheSplit_AndTakesTheCarriersIdentity()
        {
            var recs = DunaCase(out var trees);
            using (var rig = new ControllerRig(recs, trees, 0))
            {
                rig.Engine.ghostStates[1] = new GhostPlaybackState();
                Assert.False(rig.Frame(SplitUT - 1, 10f));   // first frame: arms the window
                Assert.False(rig.Frame(SplitUT - 0.5, 10.1f));
                Assert.True(rig.Frame(SplitUT + 0.02, 10.2f));
                Assert.False(rig.Frame(SplitUT + 0.5, 10.3f));
                Assert.False(rig.Frame(SplitUT + 1, 10.4f));
                Assert.Equal(new List<int> { 1 }, rig.Transfers);
                Assert.Equal(ChildGuid, rig.Watch.WatchedIdentityGuid);
                Assert.Contains(logLines, l => l.Contains("[CameraFollow]")
                    && l.Contains("Control left the watched vessel at split bp=" + BpId)
                    && l.Contains("from=#0") && l.Contains("to=#1")
                    && l.Contains("carried=landerCabinSmall:3501157630,probeCoreOcto2.v2:98638078"));
            }
        }

        [Fact]
        public void Controller_WaitsForTheCarriersGhost_ThenMoves()
        {
            var recs = DunaCase(out var trees);
            using (var rig = new ControllerRig(recs, trees, 0))
            {
                Assert.False(rig.Frame(SplitUT - 1, 10f));
                Assert.False(rig.Frame(SplitUT + 0.02, 10.1f));
                Assert.False(rig.Frame(SplitUT + 0.1, 10.3f));
                Assert.Empty(rig.Transfers);
                rig.Engine.ghostStates[1] = new GhostPlaybackState();
                Assert.True(rig.Frame(SplitUT + 0.2, 10.4f));
                Assert.Equal(new List<int> { 1 }, rig.Transfers);
            }
        }

        [Fact]
        public void Controller_GivesUpAfterThreeRealSeconds()
        {
            var recs = DunaCase(out var trees);
            using (var rig = new ControllerRig(recs, trees, 0))
            {
                Assert.False(rig.Frame(SplitUT - 1, 10f));
                Assert.False(rig.Frame(SplitUT + 0.02, 10.1f));
                Assert.False(rig.Frame(SplitUT + 1, 13.2f));
                Assert.Contains(logLines, l => l.Contains("[CameraFollow]") && l.Contains("Control split follow gave up at split bp=" + BpId));
                rig.Engine.ghostStates[1] = new GhostPlaybackState();
                Assert.False(rig.Frame(SplitUT + 2, 13.3f));
                Assert.Empty(rig.Transfers);
                Assert.Equal(ParentGuid, rig.Watch.WatchedIdentityGuid);
            }
        }

        // A watch started after the split, or a clock that went back, never asks behind the clock.
        [Fact]
        public void Controller_WatchStartedPastTheSplit_OrClockBack_NoMove()
        {
            var recs = DunaCase(out var trees);
            using (var rig = new ControllerRig(recs, trees, 0))
            {
                rig.Engine.ghostStates[1] = new GhostPlaybackState();
                Assert.False(rig.Frame(SplitUT + 5, 10f));
                Assert.False(rig.Frame(SplitUT + 6, 10.1f));
                Assert.False(rig.Frame(SplitUT - 5, 10.2f));   // rewind: re-arms at the new clock
                Assert.Empty(rig.Transfers);
                Assert.True(rig.Frame(SplitUT + 0.1, 10.3f)); // crossing forward again asks again
            }
        }

        [Fact]
        public void Controller_ParentKeepsControl_StaysAndLogsTheReason()
        {
            var parentCtrls = LanderControllers();
            parentCtrls.Add(Ctrl("CrewedPod", "Mark2Cockpit", 777u));
            var recs = DunaCase(out var trees, parentCtrls);
            using (var rig = new ControllerRig(recs, trees, 0))
            {
                rig.Engine.ghostStates[1] = new GhostPlaybackState();
                rig.Frame(SplitUT - 1, 10f);
                Assert.False(rig.Frame(SplitUT + 1, 10.1f));
                Assert.Empty(rig.Transfers);
                Assert.Contains(logLines, l => l.Contains("[CameraFollow]")
                    && l.Contains("Control split: the watch stays on #0") && l.Contains("reason=parent-keeps-control"));
            }
        }

        // A looped recording's watch is moved by the loop's own hand-over, never by this follow.
        [Fact]
        public void Controller_LoopedRecording_StandsDown()
        {
            var recs = DunaCase(out var trees);
            recs[0].LoopPlayback = true;
            Assert.True(GhostPlaybackEngine.ShouldLoopPlayback(recs[0]));
            using (var rig = new ControllerRig(recs, trees, 0))
            {
                rig.Engine.ghostStates[1] = new GhostPlaybackState();
                rig.Frame(SplitUT - 1, 10f);
                Assert.False(rig.Frame(SplitUT + 1, 10.1f));
                Assert.Empty(rig.Transfers);
                Assert.Contains(logLines, l => l.Contains("[CameraFollow]")
                    && l.Contains("Control split follow stands down for #0") && l.Contains(": looped"));
            }
        }

        // A loop unit member's watch is moved by the unit's own hand-over.
        [Fact]
        public void Controller_LoopUnitMember_StandsDown()
        {
            var recs = DunaCase(out var trees);
            using (var rig = new ControllerRig(recs, trees, 0))
            {
                double start = recs[0].StartUT, end = recs[0].EndUT;
                var unit = new GhostPlaybackLogic.LoopUnit(
                    ownerIndex: 0, memberIndices: new[] { 0, 1 },
                    spanStartUT: start, spanEndUT: end, cadenceSeconds: end - start, phaseAnchorUT: start);
                rig.Engine.SetLoopUnits(new GhostPlaybackLogic.LoopUnitSet(
                    new Dictionary<int, GhostPlaybackLogic.LoopUnit> { { 0, unit } },
                    new Dictionary<int, int> { { 0, 0 }, { 1, 0 } }));
                rig.Engine.ghostStates[1] = new GhostPlaybackState();
                rig.Frame(SplitUT - 1, 10f);
                Assert.False(rig.Frame(SplitUT + 1, 10.1f));
                Assert.Empty(rig.Transfers);
                Assert.Contains(logLines, l => l.Contains("[CameraFollow]")
                    && l.Contains("Control split follow stands down for #0") && l.Contains(": loop-unit-member"));
            }
        }

        // A running Profile jump moves the watch itself along the row's vessel (13.9).
        [Fact]
        public void Controller_ProfileJumpFollowRunning_StandsDown()
        {
            var recs = DunaCase(out var trees);
            bool prevFollow = RewatchSession.followActive;
            try
            {
                using (var rig = new ControllerRig(recs, trees, 0))
                {
                    rig.Engine.ghostStates[1] = new GhostPlaybackState();
                    RewatchSession.followActive = true;
                    rig.Frame(SplitUT - 1, 10f);
                    Assert.False(rig.Frame(SplitUT + 1, 10.1f));
                    Assert.Empty(rig.Transfers);
                    Assert.Contains(logLines, l => l.Contains("[CameraFollow]")
                        && l.Contains("Control split follow stands down for #0") && l.Contains(": jump-follow"));
                }
            }
            finally
            {
                RewatchSession.followActive = prevFollow;
            }
        }

        // Source gate: the follow runs every frame of every watch, after the end hold.
        [Fact]
        public void UpdateWatchCamera_CallsTheFollowAfterTheEndHold()
        {
            string src = SourceScanText.StripCSharpComments(SourceScanText.ReadSourceText(System.IO.Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "..",
                "Source", "Parsek", "Controllers", "WatchModeController.cs")));
            int body = src.IndexOf("internal void UpdateWatchCamera()", StringComparison.Ordinal);
            Assert.True(body >= 0);
            int hold = src.IndexOf("if (ProcessWatchEndHoldTimer())", body, StringComparison.Ordinal);
            int follow = src.IndexOf("if (TryFollowControlAtContinuingSplit())", body, StringComparison.Ordinal);
            int retarget = src.IndexOf("if (TryResolveOverlapRetarget())", body, StringComparison.Ordinal);
            Assert.True(hold > body && follow > hold && retarget > follow);
        }
    }
}
