using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>Which clips make up a ghost kerbal's pose, and which prop he holds.</summary>
    public class KerbalPoseResolverTests
    {
        private const uint Pid = 5u;

        private static float[] Lengths()
        {
            var lengths = new float[(int)KerbalClip.Count];
            for (int i = 1; i < lengths.Length; i++) lengths[i] = 2f;
            lengths[(int)KerbalClip.JumpStillEnd] = 0.6f;
            lengths[(int)KerbalClip.playingGolf] = 14f;
            return lengths;
        }

        private static KerbalMotionTimeline Timeline(params (double ut, EvaMotion motion)[] spans)
        {
            var timeline = new KerbalMotionTimeline();
            foreach (var s in spans) timeline.Add(s.ut, s.motion, s.ut);
            return timeline;
        }

        private static List<KerbalClipSample> Pose(KerbalMotionTimeline timeline, double ut, bool jetpack = false, float[] lengths = null)
        {
            var into = new List<KerbalClipSample>();
            KerbalPoseResolver.Resolve(timeline, ut, jetpack, lengths ?? Lengths(), into);
            return into;
        }

        private static float WeightOf(List<KerbalClipSample> pose, KerbalClip clip)
            => pose.Where(s => s.clip == clip).Sum(s => s.weight);

        [Fact]
        public void AWalkRepeatsItsClipAndFadesInFromStanding()
        {
            KerbalMotionTimeline timeline = Timeline((0, EvaMotion.Idle), (10, EvaMotion.WalkForward));
            List<KerbalClipSample> fading = Pose(timeline, 10.1);
            Assert.Equal(0.5f, WeightOf(fading, KerbalClip.walkFwd), 0.0005f);
            Assert.Equal(0.5f, WeightOf(fading, KerbalClip.idle), 0.0005f);

            KerbalClipSample walk = Assert.Single(Pose(timeline, 15.0));
            Assert.Equal(KerbalClip.walkFwd, walk.clip);
            Assert.Equal(1f, walk.weight, 0.0005f);
            Assert.Equal(1f, walk.seconds, 0.0005f);
        }

        [Fact]
        public void TheMotionLayerAlwaysAddsUpToOne()
        {
            KerbalMotionTimeline timeline = Timeline((0, EvaMotion.Idle), (1, EvaMotion.WalkForward), (1.1, EvaMotion.Float),
                (1.2, EvaMotion.Run), (1.3, EvaMotion.JumpForward), (1.6, EvaMotion.Float), (2, EvaMotion.LandForward),
                (2.2, EvaMotion.Run), (2.4, EvaMotion.Idle));
            timeline.Gee = 0.4;
            timeline.AddJetpackEdge(1.55, true);
            for (double ut = 0.0; ut < 4.0; ut += 0.01)
                Assert.Equal(1f, Pose(timeline, ut).Where(s => s.layer == KerbalClipLayer.Motion).Sum(s => s.weight), 0.0005f);
        }

        [Fact]
        public void AClipSharedByTwoFadingMotionsAppearsOnce()
        {
            List<KerbalClipSample> pose = Pose(
                Timeline((0, EvaMotion.WalkForward), (5, EvaMotion.Idle), (5.05, EvaMotion.WalkForward)), 5.1);
            Assert.Equal(1, pose.Count(s => s.clip == KerbalClip.walkFwd));
            Assert.Equal(0.1f, pose.Single(s => s.clip == KerbalClip.walkFwd).seconds - 0f, 0.05f);
        }

        // KerbalEVA.jump_OnEnter and land_OnEnter set these clip times (decompiled, KSP 1.12.5).
        [Theory]
        [InlineData((int)EvaMotion.JumpStill, (int)KerbalClip.JumpStillStart, 0f, 0.3f)]
        [InlineData((int)EvaMotion.JumpForward, (int)KerbalClip.JumpFwdStart, 0.3f, 0.7f)]
        [InlineData((int)EvaMotion.LandStill, (int)KerbalClip.JumpStillEnd, 0.2f, 0.6f)]
        [InlineData((int)EvaMotion.LandForward, (int)KerbalClip.JumpFwdEnd, 0.4f, 0.8f)]
        public void AJumpAndALandingStartWhereStockStartsThem(int motion, int clip, float after01, float after05)
        {
            KerbalMotionTimeline timeline = Timeline((10, (EvaMotion)motion));
            Assert.Equal(after01, Pose(timeline, 10.1).Single(s => s.clip == (KerbalClip)clip).seconds, 0.0005f);
            Assert.Equal(after05, Pose(timeline, 10.5).Single(s => s.clip == (KerbalClip)clip).seconds, 0.0005f);
        }

        [Fact]
        public void ALandingPlaysOnOverTheIdleAfterIt_ButNotOverALadder()
        {
            KerbalMotionTimeline timeline = Timeline((0, EvaMotion.Float), (10, EvaMotion.LandStill), (10.1, EvaMotion.Idle));
            Assert.Equal(1f, WeightOf(Pose(timeline, 10.2), KerbalClip.JumpStillEnd), 0.0005f);
            Assert.Equal(0.5f, WeightOf(Pose(timeline, 10.4), KerbalClip.JumpStillEnd), 0.005f);
            Assert.Equal(0f, WeightOf(Pose(timeline, 10.51), KerbalClip.JumpStillEnd), 0.0005f);

            timeline = Timeline((0, EvaMotion.Float), (10, EvaMotion.LandStill), (10.1, EvaMotion.LadderUp));
            Assert.Equal(0f, WeightOf(Pose(timeline, 10.35), KerbalClip.JumpStillEnd), 0.0005f);
        }

        [Fact]
        public void AMotionThatPlaysOnceHoldsItsLastFrame()
        {
            Assert.Equal(2f, Pose(Timeline((0, EvaMotion.PlantFlag)), 50.0).Single().seconds);
        }

        [Fact]
        public void TheWalkTurnsIntoASkipAsGravityFalls()
        {
            KerbalMotionTimeline timeline = Timeline((0, EvaMotion.WalkForward));
            Assert.Equal(0f, WeightOf(Pose(timeline, 5), KerbalClip.walkLowGee));
            timeline.Gee = 0.166;
            Assert.Equal(0.5f, WeightOf(Pose(timeline, 5), KerbalClip.walkLowGee), 0.0005f);
        }

        [Fact]
        public void TheJetpackTakesTheHandsAndIsPutOnOnce()
        {
            KerbalMotionTimeline timeline = Timeline((0, EvaMotion.Float));
            timeline.AddJetpackEdge(10, true);
            Assert.False(Pose(timeline, 9.9).Single().jetpack);
            List<KerbalClipSample> opening = Pose(timeline, 11.0);
            Assert.True(opening.Single(s => s.layer == KerbalClipLayer.Motion).jetpack);
            Assert.Equal(1f, opening.Single(s => s.clip == KerbalClip.packExtend).seconds, 0.0005f);
            Assert.DoesNotContain(Pose(timeline, 13.0), s => s.clip == KerbalClip.packExtend);
            // Out since before the recording: nothing opens.
            Assert.True(Assert.Single(Pose(Timeline((0, EvaMotion.Float)), 0.5, jetpack: true)).jetpack);
        }

        [Fact]
        public void ASuitWithoutTheClipStandsStill()
        {
            float[] lengths = Lengths();
            lengths[(int)KerbalClip.playingGolf] = 0f;
            Assert.Equal(KerbalClip.idle, Pose(Timeline((0, EvaMotion.Golf)), 3, false, lengths).Single().clip);
        }

        [Fact]
        public void TheWeldingGunIsDrawnOverTheStanceAndStaysInHandUntilPutAway()
        {
            KerbalMotionTimeline timeline = Timeline((0, EvaMotion.Idle), (10, EvaMotion.WeldGunDraw), (12, EvaMotion.WalkForward),
                (20, EvaMotion.Weld), (23, EvaMotion.Idle), (30, EvaMotion.WeldGunPutAway), (32, EvaMotion.Idle));
            List<KerbalClipSample> drawing = Pose(timeline, 11.0);
            Assert.Equal(1f, WeightOf(drawing, KerbalClip.weldGunDraw), 0.0005f);
            Assert.Equal(1f, WeightOf(drawing, KerbalClip.idle), 0.0005f);
            Assert.Equal(1f, WeightOf(Pose(timeline, 15.0), KerbalClip.weldGunLift), 0.0005f);
            Assert.Equal(0f, WeightOf(Pose(timeline, 21.0), KerbalClip.weldGunLift), 0.0005f);
            Assert.Equal(0f, WeightOf(Pose(timeline, 35.0), KerbalClip.weldGunLift), 0.0005f);

            Assert.Equal(GhostKerbalProps.KerbalPropKind.None, Prop(timeline, 9));
            Assert.Equal(GhostKerbalProps.KerbalPropKind.None, Prop(timeline, 10.3));
            Assert.Equal(GhostKerbalProps.KerbalPropKind.WeldGun, Prop(timeline, 10.6));
            Assert.Equal(GhostKerbalProps.KerbalPropKind.WeldGun, Prop(timeline, 25));
            Assert.Equal(GhostKerbalProps.KerbalPropKind.WeldGun, Prop(timeline, 30.5));
            Assert.Equal(GhostKerbalProps.KerbalPropKind.None, Prop(timeline, 31.5));
        }

        [Fact]
        public void TheFlagIsHisFromTheFirstMoveUntilItIsNamed()
        {
            // The second planting was given up; the name of the third was typed for 12 s.
            KerbalMotionTimeline timeline = Timeline((0, EvaMotion.Idle), (10, EvaMotion.PlantFlag), (17.5, EvaMotion.Idle),
                (30, EvaMotion.PlantFlag), (32, EvaMotion.Idle), (40, EvaMotion.PlantFlag), (47.5, EvaMotion.Idle));
            var flags = new List<FlagEvent> { new FlagEvent { ut = 17.5 }, new FlagEvent { ut = 59.5 } };
            int Flag(double ut, out double seconds) => GhostKerbalFlag.At(timeline, flags, ut, out seconds);
            Assert.Equal(-1, Flag(9, out _));
            Assert.Equal(0, Flag(12, out double into));
            Assert.Equal(2.0, into, 6);
            Assert.Equal(-1, Flag(17.5, out _));
            Assert.Equal(-1, Flag(31, out _));
            Assert.Equal(-1, Flag(35, out _));
            Assert.Equal(1, Flag(41, out _));
            Assert.Equal(1, Flag(55, out into));
            Assert.Equal(15.0, into, 6);
            Assert.Equal(-1, Flag(60, out _));
            Assert.Equal(-1, GhostKerbalFlag.At(timeline, new List<FlagEvent>(), 12, out _));
        }

        [Fact]
        public void EachExperimentHasItsProp()
        {
            Assert.Equal(GhostKerbalProps.KerbalPropKind.Golf, Prop(Timeline((0, EvaMotion.Golf)), 0.05f));
            Assert.Equal(GhostKerbalProps.KerbalPropKind.Banana, Prop(Timeline((0, EvaMotion.Banana)), 0.05f));
            Assert.Equal(GhostKerbalProps.KerbalPropKind.Wingnut, Prop(Timeline((0, EvaMotion.Wingnut)), 0.05f));
            Assert.Equal(GhostKerbalProps.KerbalPropKind.WingnutJetpack, Prop(Timeline((0, EvaMotion.Wingnut)), 1, true));
            Assert.Equal(GhostKerbalProps.KerbalPropKind.Hammer, Prop(Timeline((0, EvaMotion.RockSample)), 0.05f));
        }

        private static GhostKerbalProps.KerbalPropKind Prop(KerbalMotionTimeline timeline, double ut, bool jetpack = false)
            => GhostKerbalProps.At(timeline, ut, jetpack, 2f, out _);

        [Fact]
        public void ALeanGoesOnTopOfTheLadderPose()
        {
            List<KerbalClipSample> pose = Pose(Timeline((0, EvaMotion.LadderIdle), (5, EvaMotion.LadderLeanLeft)), 6);
            Assert.Equal(1f, WeightOf(pose, KerbalClip.ladderIdle), 0.0005f);
            KerbalClipSample lean = pose.Single(s => s.clip == KerbalClip.ladderLeanLeft);
            Assert.Equal(KerbalClipLayer.Lean, lean.layer);
            Assert.Equal(0.4f, lean.seconds, 0.0005f);
        }

        [Fact]
        public void AMotionOfANewerBuildKeepsTheOneBeforeIt()
        {
            KerbalMotionTimeline timeline = KerbalMotionTimeline.FromEvents(new List<PartEvent>
            {
                new PartEvent { ut = 1, partPersistentId = Pid, eventType = PartEventType.EvaMotionChanged, value = (int)EvaMotion.Run },
                new PartEvent { ut = 2, partPersistentId = Pid, eventType = PartEventType.EvaMotionChanged, value = 999 },
                new PartEvent { ut = 3, partPersistentId = Pid + 1, eventType = PartEventType.EvaMotionChanged, value = (int)EvaMotion.Idle },
            }, Pid);
            Assert.Equal(EvaMotion.Run, Assert.Single(timeline.Spans).motion);
        }

        [Fact]
        public void ASeedInTheMiddleOfAWalkDoesNotRestartIt()
        {
            KerbalMotionTimeline timeline = Timeline((0, EvaMotion.WalkForward), (5, EvaMotion.WalkForward));
            Assert.Single(timeline.Spans);
            timeline = Timeline((0, EvaMotion.Golf));
            timeline.Add(5, EvaMotion.Golf, 0.004);
            Assert.Single(timeline.Spans);
            timeline.Add(20, EvaMotion.Golf, 20);
            Assert.Equal(2, timeline.Spans.Count);
        }

        [Fact]
        public void ShardsFlyTheSameWayEveryTime_WithinStocksSpeed()
        {
            for (int i = 0; i < 25; i++)
            {
                Assert.Equal(GhostKerbalProps.ShardVelocity(i), GhostKerbalProps.ShardVelocity(i));
                Assert.InRange(GhostKerbalProps.ShardVelocity(i).y, 0f, 1.5f);
            }
            Assert.NotEqual(GhostKerbalProps.ShardVelocity(1), GhostKerbalProps.ShardVelocity(2));
        }
    }
}
