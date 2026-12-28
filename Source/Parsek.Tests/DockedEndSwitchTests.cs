using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// An arm that walks (<see cref="DockedEndSwitch"/>): docked at both ends it lets go of one, the
    /// mod turns its part tree round, and the ghost must hold it by the other end.
    /// Tree: ship 1 has modules 2 and 3; the arm 10-11-12-13 hangs on module 2 by 10, and 14 sits on 11.
    /// </summary>
    [Collection("Sequential")]
    public class DockedEndSwitchTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public DockedEndSwitchTests()
        {
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
        }

        public void Dispose()
        {
            DockedEndSwitchCall.End();
            ParsekLog.ResetTestOverrides();
        }

        private static Dictionary<uint, List<uint>> Tree() => new Dictionary<uint, List<uint>>
        {
            { 1, new List<uint> { 2, 3 } },
            { 2, new List<uint> { 10 } },
            { 10, new List<uint> { 11 } },
            { 11, new List<uint> { 12, 14 } },
            { 12, new List<uint> { 13 } },
        };

        private static DockedEndSwitch Switch(uint holding, uint on, uint released) => new DockedEndSwitch
        {
            HoldingPid = holding,
            OnPid = on,
            ReleasedPid = released,
            Pos = new Vector3(0.25f, -3.5f, 1e-4f),
            Rot = new Quaternion(0.5f, -0.5f, 0.5f, 0.5f),
        };

        private static uint[] Below(Dictionary<uint, List<uint>> tree, uint top)
            => GhostPlaybackLogic.CollectSubtree(tree, top).OrderBy(p => p).ToArray();

        private static void AssertSame(Vector3 expected, Vector3 actual)
        {
            Assert.Equal(expected.x, actual.x, 1e-3f);
            Assert.Equal(expected.y, actual.y, 1e-3f);
            Assert.Equal(expected.z, actual.z, 1e-3f);
        }

        private static Quaternion Turn(float x, float y, float z, float degrees)
        {
            double half = degrees * Math.PI / 360.0;
            double s = Math.Sin(half) / Math.Sqrt(x * x + y * y + z * z);
            return new Quaternion((float)(x * s), (float)(y * s), (float)(z * s), (float)Math.Cos(half));
        }

        [Fact]
        public void TheEventKeepsTheSwitchThroughASave()
        {
            var rec = new Recording { RecordingId = "walk" };
            rec.PartEvents.Add(Switch(13, 3, 10).ToEvent(120.5));
            var node = new ConfigNode("RECORDING");
            TrajectoryTextSidecarCodec.SerializeTrajectoryInto(node, rec);
            var loaded = new Recording { RecordingId = "walk" };
            TrajectoryTextSidecarCodec.DeserializeTrajectoryFrom(node, loaded);

            PartEvent evt = Assert.Single(loaded.PartEvents);
            Assert.Equal(120.5, evt.ut);
            Assert.True(DockedEndSwitch.TryParse(evt, out DockedEndSwitch back));
            Assert.Equal(13u, back.HoldingPid);
            Assert.Equal(3u, back.OnPid);
            Assert.Equal(10u, back.ReleasedPid);
            Assert.Equal(0.25f, back.Pos.x);
            Assert.Equal(-3.5f, back.Pos.y);
            Assert.Equal(1e-4f, back.Pos.z, 1e-6f);
            Assert.Equal(-0.5f, back.Rot.y);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("canadarm2")]
        [InlineData("on=3;released=10;pos=0/0;rot=0/0/0/1")]
        [InlineData("on=3;released=10;pos=0/0/NaN;rot=0/0/0/1")]
        [InlineData("on=3;released=10;pos=0/0/0;rot=0/0/0/0")]
        [InlineData("released=10;pos=0/0/0;rot=0/0/0/1")]
        public void AnUnreadableSwitchIsRefused(string details)
        {
            Assert.False(DockedEndSwitch.TryParse(new PartEvent
            { eventType = PartEventType.DockedEndSwitched, partPersistentId = 13, partName = details }, out _));
        }

        [Fact]
        public void ThePoseIsTheHoldingPartsInTheFrameOfTheHeldOne()
        {
            Quaternion onRot = Turn(0, 0, 1, 90);
            Quaternion rel = Turn(1, 0, 0, 180);
            DockedEndSwitch.RelativePose(new Vector3(1, 2, 3), onRot,
                new Vector3(1, 2, 3) + onRot * new Vector3(0, 5, 0), onRot * rel, out Vector3 pos, out Quaternion rot);

            AssertSame(new Vector3(0, 5, 0), pos);
            AssertSame(rel * Vector3.up, rot * Vector3.up);
        }

        [Fact]
        public void TheArmTurnsRoundInThePartTree()
        {
            Dictionary<uint, List<uint>> before = Tree();
            Dictionary<uint, List<uint>> after = GhostPlaybackLogic.RehangArm(before, 10, 13, 3);

            Assert.Equal(new uint[] { 2 }, Below(after, 2));
            Assert.Equal(new uint[] { 3, 10, 11, 12, 13, 14 }, Below(after, 3));
            Assert.Equal(new uint[] { 10, 11, 14 }, Below(after, 11));
            Assert.Equal(new uint[] { 2, 10, 11, 12, 13, 14 }, Below(before, 2));

            // The next step of the walk: 10 takes hold of module 2 again and 13 lets go.
            Dictionary<uint, List<uint>> back = GhostPlaybackLogic.RehangArm(after, 13, 10, 2);
            foreach (uint pid in new uint[] { 1, 2, 3, 10, 11, 12, 13, 14 })
                Assert.Equal(Below(before, pid), Below(back, pid));
        }

        [Theory]
        [InlineData(10u, 3u, 1u)]    // the holding part is not on the arm
        [InlineData(13u, 10u, 3u)]   // a snapshot taken after the switch
        [InlineData(10u, 13u, 14u)]  // the arm cannot hold on to itself
        [InlineData(10u, 13u, 13u)]
        public void ASwitchThatDoesNotFitTheTreeChangesNothing(uint released, uint holding, uint on)
        {
            Assert.Null(GhostPlaybackLogic.RehangArm(Tree(), released, holding, on));
        }

        [Fact]
        public void TheMovePutsTheHoldingEndWhereItWasRecorded()
        {
            Vector3 onPos = new Vector3(4, -1, 2), relPos = new Vector3(0, 1.5f, 0);
            Quaternion onRot = Turn(1, 2, 3, 40), relRot = Turn(0, 0, 1, 180);
            Vector3 holdingPos = new Vector3(-6, 3, 9);
            Quaternion holdingRot = Turn(3, -1, 0.5f, 130);

            GhostPlaybackLogic.ComputeDockedArmMove(onPos, onRot, relPos, relRot, holdingPos, holdingRot,
                out Vector3 movePos, out Quaternion moveRot);

            AssertSame(onPos + onRot * relPos, moveRot * holdingPos + movePos);
            AssertSame(onRot * relRot * Vector3.right, moveRot * holdingRot * Vector3.right);
            AssertSame(onRot * relRot * Vector3.up, moveRot * holdingRot * Vector3.up);
        }

        // ------------------------------------------------------ several walks: pieces of a small station
        //
        // Flat on x: ship part 1 at 0, its fixtures 2 (x=0, y=1), 3 (x=5) and 4 (x=9). The arm is
        // 10-11-12 (base, joint, tip); it carries module 20-21, whose ring is 21. Every pose below is
        // what the joints give; the joint of the arm turns 11, 12, 20 and 21 about 10.

        private struct Stand { public Vector3 Pos; public Quaternion Rot; }

        private static Dictionary<uint, Stand> JointPoses(float jointDegrees)
        {
            var poses = new Dictionary<uint, Stand>();
            void Put(uint pid, float x, float y, bool swings)
            {
                Quaternion turn = swings ? Turn(0, 0, 1, jointDegrees) : Quaternion.identity;
                Vector3 pivot = new Vector3(0, 1, 0);
                poses[pid] = new Stand { Pos = pivot + turn * (new Vector3(x, y, 0) - pivot), Rot = turn };
            }
            Put(1, 0, 0, false);
            Put(2, 0, 1, false);
            Put(3, 5, 0, false);
            Put(4, 9, 0, false);
            Put(10, 0, 1, false);
            Put(11, 0, 2, true);
            Put(12, 0, 4, true);
            Put(20, 0, 5, true);
            Put(21, 0, 6, true);
            return poses;
        }

        private static Dictionary<uint, List<uint>> Station() => new Dictionary<uint, List<uint>>
        {
            { 1, new List<uint> { 2, 3, 4 } },
            { 2, new List<uint> { 10 } },
            { 10, new List<uint> { 11 } },
            { 11, new List<uint> { 12 } },
            { 12, new List<uint> { 20 } },
            { 20, new List<uint> { 21 } },
        };

        private static DockedEndSwitch On(uint holding, uint on, uint released) => new DockedEndSwitch
        { HoldingPid = holding, OnPid = on, ReleasedPid = released, Pos = new Vector3(0, 1, 0), Rot = Quaternion.identity };

        /// <summary>Plays the switches the way playback does and returns where every part stands.</summary>
        private static Dictionary<uint, Stand> Play(float jointDegrees, params DockedEndSwitch[] switches)
        {
            Dictionary<uint, List<uint>> snapshot = Station(), tree = snapshot;
            var arms = new GhostDockedArms();
            foreach (DockedEndSwitch s in switches)
            {
                Dictionary<uint, List<uint>> next = GhostPlaybackLogic.RehangArm(tree, s.ReleasedPid, s.HoldingPid, s.OnPid);
                Assert.NotNull(next);
                GhostPlaybackLogic.SwitchLinks(arms, tree, s);
                tree = next;
            }
            arms.pieces = GhostPlaybackLogic.BuildDockedPieces(snapshot, arms.released, arms.links);
            Dictionary<uint, Stand> joints = JointPoses(jointDegrees);
            var stands = new Dictionary<uint, Stand>(joints);
            foreach (GhostDockedPiece piece in arms.pieces)
            {
                GhostPlaybackLogic.MoveDockedPiece(arms.pieces, piece, joints[piece.onPid].Pos, joints[piece.onPid].Rot,
                    joints[piece.partPid].Pos, joints[piece.partPid].Rot);
                foreach (uint pid in piece.partPids)
                    stands[pid] = new Stand
                    {
                        Pos = piece.moveRot * joints[pid].Pos + piece.movePos,
                        Rot = piece.moveRot * joints[pid].Rot,
                    };
            }
            return stands;
        }

        private static void AssertStandsOn(Dictionary<uint, Stand> stands, uint pid, uint on)
        {
            AssertSame(stands[on].Pos + stands[on].Rot * new Vector3(0, 1, 0), stands[pid].Pos);
            AssertSame(stands[on].Rot * Vector3.right, stands[pid].Rot * Vector3.right);
        }

        [Fact]
        public void TheArmAndWhatItCarriesHangByTheRingThatHolds()
        {
            Dictionary<uint, Stand> stands = Play(30f, On(21, 3, 10));
            AssertStandsOn(stands, 21, 3);
            // The module stays, the base end swings with the joint.
            AssertSame(new Vector3(5, 0, 0), stands[20].Pos);
            AssertSame(Turn(0, 0, 1, -30f) * Vector3.up, stands[10].Rot * Vector3.up);
        }

        [Fact]
        public void AModuleTheArmPutDownStaysWhenTheArmWalksOn()
        {
            // The ring 21 docks at 3 and the base lets go; the base docks at 4 and the tip lets go of 20.
            DockedEndSwitch[] walk = { On(21, 3, 10), On(10, 4, 12) };
            foreach (float joint in new[] { 0f, 30f, 75f })
            {
                Dictionary<uint, Stand> stands = Play(joint, walk);
                AssertStandsOn(stands, 21, 3);
                AssertSame(new Vector3(5, 0, 0), stands[20].Pos);
                AssertStandsOn(stands, 10, 4);
                // The arm itself still bends at its joint only.
                Assert.Equal(1f, (stands[11].Pos - stands[10].Pos).magnitude, 1e-3f);
                Assert.Equal(2f, (stands[12].Pos - stands[11].Pos).magnitude, 1e-3f);
            }
        }

        [Fact]
        public void AModuleTakenUpAgainGoesWithTheArm()
        {
            // As above, then the tip takes the module by 20 again and the ring 21 lets go of 3.
            DockedEndSwitch[] walk = { On(21, 3, 10), On(10, 4, 12), On(20, 12, 21) };
            Dictionary<uint, Stand> stands = Play(45f, walk);
            AssertStandsOn(stands, 10, 4);
            AssertStandsOn(stands, 20, 12);
            Assert.Equal(1f, (stands[21].Pos - stands[20].Pos).magnitude, 1e-3f);

            // The arm turns round once more: it now holds the module by a link recorded the other way.
            stands = Play(45f, walk[0], walk[1], walk[2], On(21, 2, 10));
            AssertStandsOn(stands, 21, 2);
            AssertStandsOn(stands, 20, 12);
        }

        [Fact]
        public void AnArmThatWalksBackStandsAsInTheSnapshot()
        {
            DockedEndSwitch home = On(10, 2, 21);
            home.Pos = Vector3.zero;
            Dictionary<uint, Stand> stands = Play(40f, On(21, 3, 10), home), joints = JointPoses(40f);
            foreach (uint pid in joints.Keys) AssertSame(joints[pid].Pos, stands[pid].Pos);
        }

        [Fact]
        public void AWalkThatStartsOverForgetsEverySwitch()
        {
            Dictionary<uint, List<uint>> snapshot = Station();
            var state = new GhostPlaybackState
            {
                snapshotPartTree = snapshot,
                partTree = GhostPlaybackLogic.RehangArm(snapshot, 10, 21, 3),
                dockedArms = new GhostDockedArms(),
            };
            GhostPlaybackLogic.RestoreRoboticSpawnBaselines(state);
            Assert.Null(state.dockedArms);
            Assert.Null(state.snapshotPartTree);
            Assert.Same(snapshot, state.partTree);
        }

        [Fact]
        public void EverySwitchIsCarriedOverASplit()
        {
            var rec = new Recording { RecordingId = "walk" };
            for (int i = 0; i <= 4; i++) rec.Points.Add(new TrajectoryPoint { ut = 10 + i * 10, bodyName = "Kerbin" });
            rec.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.ExoBallistic,
                referenceFrame = ReferenceFrame.Absolute,
                startUT = 10,
                endUT = 50,
                sampleRateHz = 1f,
                minAltitude = float.NaN,
                maxAltitude = float.NaN,
                frames = new List<TrajectoryPoint>(rec.Points),
            });
            rec.PartEvents.Add(Switch(13, 3, 10).ToEvent(15));
            rec.PartEvents.Add(Switch(10, 2, 13).ToEvent(25));
            rec.PartEvents.Add(Switch(13, 3, 10).ToEvent(45));

            Recording tail = RecordingOptimizer.SplitAtUT(rec, 30.0);

            Assert.Equal(new uint[] { 13, 10, 13 }, tail.PartEvents.Select(e => e.partPersistentId).ToArray());
            Assert.All(tail.PartEvents, e => Assert.True(DockedEndSwitch.TryParse(e, out _)));
        }

        [Fact]
        public void OnlyTheVesselTheCallRunsOnIsSpared()
        {
            Assert.False(DockedEndSwitchCall.IsRunningOn(0));
            DockedEndSwitchCall.Begin(77);
            Assert.True(DockedEndSwitchCall.IsRunningOn(77));
            Assert.False(DockedEndSwitchCall.IsRunningOn(78));
            DockedEndSwitchCall.End();
            Assert.False(DockedEndSwitchCall.IsRunningOn(77));
        }

        private static string Read(string file) => SourceScanText.ReadCode(System.IO.Path.GetFullPath(
            System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "Parsek", "Recording", file)));

        [Fact]
        public void BothRecordersSpareTheJointBreakOfAWalkingArm()
        {
            // The mod breaks the arm's attach joint in the call; read as a separation the replay hid the arm.
            string foreground = Read("FlightRecorder.PartEvents.cs");
            string background = Read("BackgroundRecorder.GameEventHandlers.cs");
            int guard = foreground.IndexOf("DockedEndSwitchCall.IsRunningOn", StringComparison.Ordinal);
            Assert.InRange(guard, 1, foreground.IndexOf("MarkJointChildDecoupled(joint", StringComparison.Ordinal));
            int bgGuard = background.IndexOf("DockedEndSwitchCall.IsRunningOn", StringComparison.Ordinal);
            Assert.InRange(bgGuard, 1, background.IndexOf("\"child-separated-again\"", StringComparison.Ordinal));
        }
    }
}
