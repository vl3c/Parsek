using System;
using System.Collections.Generic;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// A ghost parachute opens each stage over stock's clip time (todo
    /// GHOST-DEPLOY-MOTION-TIMING-2026-11-26 item 3): stock plays the semi clip from the
    /// SEMIDEPLOYED switch at <c>semiDeploymentSpeed</c> and the full clip from the DEPLOYED switch
    /// at <c>deploymentSpeed</c> (<c>ModuleParachute.PlayDeployAnimation</c>). These pin the pure
    /// halves: the stage time, the stage progress as a function of UT, the curve segment lookup,
    /// the start-seed rule, the spread ease and the growth state machine with no transforms.
    /// </summary>
    [Collection("Sequential")]
    public class CanopyGrowthTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public CanopyGrowthTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        // ----- stage time -----

        [Fact]
        public void StageSeconds_IsTheClipOverTheModuleSpeed()
        {
            Assert.Equal(2f, GhostPlaybackLogic.CanopyStageSeconds(1f, 0.5f), 1e-4f);
            Assert.Equal(1.2f, GhostPlaybackLogic.CanopyStageSeconds(1.2f, 1f), 1e-4f);
        }

        [Fact]
        public void StageSeconds_ReadsABadSpeedAsOne_AndANoLengthClipAsNoStage()
        {
            Assert.Equal(3f, GhostPlaybackLogic.CanopyStageSeconds(3f, 0f), 1e-4f);
            Assert.Equal(3f, GhostPlaybackLogic.CanopyStageSeconds(3f, float.NaN), 1e-4f);
            Assert.True(float.IsNaN(GhostPlaybackLogic.CanopyStageSeconds(0f, 1f)));
            Assert.True(float.IsNaN(GhostPlaybackLogic.CanopyStageSeconds(float.PositiveInfinity, 1f)));
            Assert.Equal(GhostPlaybackLogic.MaxCanopyStageSeconds,
                GhostPlaybackLogic.CanopyStageSeconds(500f, 1f), 1e-4f);
        }

        // ----- progress over UT -----

        [Fact]
        public void Progress_IsLinearInTimeFromTheEvent()
        {
            Assert.Equal(0f, GhostPlaybackLogic.CanopyStageProgressAt(100.0, 100.0, 4f, out bool c0), 1e-4f);
            Assert.False(c0);
            Assert.Equal(0.25f, GhostPlaybackLogic.CanopyStageProgressAt(101.0, 100.0, 4f, out bool c1), 1e-4f);
            Assert.False(c1);
            Assert.Equal(0.75f, GhostPlaybackLogic.CanopyStageProgressAt(103.0, 100.0, 4f, out _), 1e-4f);
        }

        [Fact]
        public void Progress_IsCompleteAtAndPastTheEnd()
        {
            Assert.Equal(1f, GhostPlaybackLogic.CanopyStageProgressAt(104.0, 100.0, 4f, out bool c0));
            Assert.True(c0);
            Assert.Equal(1f, GhostPlaybackLogic.CanopyStageProgressAt(900.0, 100.0, 4f, out bool c1));
            Assert.True(c1);
        }

        [Fact]
        public void Progress_BeforeTheEvent_IsTheStart()
        {
            // A UT before the start (a scrub that has not re-walked yet) holds the stage's start.
            Assert.Equal(0f, GhostPlaybackLogic.CanopyStageProgressAt(99.0, 100.0, 4f, out bool c));
            Assert.False(c);
        }

        [Fact]
        public void Progress_SameUtTwice_ReadsTheSameValue()
        {
            float a = GhostPlaybackLogic.CanopyStageProgressAt(101.7, 100.0, 4f, out _);
            float b = GhostPlaybackLogic.CanopyStageProgressAt(101.7, 100.0, 4f, out _);
            Assert.Equal(a, b);
            Assert.Equal(0.425f, a, 1e-4f);
        }

        [Fact]
        public void Progress_WithUnusableInputs_ShowsTheEnd()
        {
            Assert.Equal(1f, GhostPlaybackLogic.CanopyStageProgressAt(double.NaN, 100.0, 4f, out bool c0));
            Assert.True(c0);
            Assert.Equal(1f, GhostPlaybackLogic.CanopyStageProgressAt(101.0, double.NaN, 4f, out bool c1));
            Assert.True(c1);
            Assert.Equal(1f, GhostPlaybackLogic.CanopyStageProgressAt(101.0, 100.0, 0f, out bool c2));
            Assert.True(c2);
            Assert.Equal(1f, GhostPlaybackLogic.CanopyStageProgressAt(101.0, 100.0, float.NaN, out bool c3));
            Assert.True(c3);
        }

        // ----- curve segment -----

        [Fact]
        public void Segment_FindsTheTwoSamplesAroundTheProgress()
        {
            // 25 samples: 24 segments.
            GhostPlaybackLogic.ResolveCanopyCurveSegment(0.5f, 25, out int i0, out int i1, out float f);
            Assert.Equal(12, i0);
            Assert.Equal(13, i1);
            Assert.Equal(0f, f, 1e-4f);
            GhostPlaybackLogic.ResolveCanopyCurveSegment(0.51f, 25, out i0, out i1, out f);
            Assert.Equal(12, i0);
            Assert.Equal(13, i1);
            Assert.Equal(0.24f, f, 1e-4f);
        }

        [Fact]
        public void Segment_ClampsAtBothEnds()
        {
            GhostPlaybackLogic.ResolveCanopyCurveSegment(-1f, 25, out int i0, out int i1, out float f);
            Assert.Equal(0, i0); Assert.Equal(0, i1); Assert.Equal(0f, f);
            GhostPlaybackLogic.ResolveCanopyCurveSegment(1f, 25, out i0, out i1, out f);
            Assert.Equal(24, i0); Assert.Equal(24, i1); Assert.Equal(0f, f);
            GhostPlaybackLogic.ResolveCanopyCurveSegment(0.9999f, 25, out i0, out i1, out f);
            Assert.Equal(23, i0); Assert.Equal(24, i1);
            Assert.InRange(f, 0.99f, 1f);
            GhostPlaybackLogic.ResolveCanopyCurveSegment(float.NaN, 25, out i0, out i1, out f);
            Assert.Equal(0, i0); Assert.Equal(0, i1);
            GhostPlaybackLogic.ResolveCanopyCurveSegment(0.5f, 1, out i0, out i1, out f);
            Assert.Equal(0, i0); Assert.Equal(0, i1);
        }

        [Fact]
        public void Lerps_AreComponentwiseAndShortestArc()
        {
            Vector3 v = GhostPlaybackLogic.LerpCanopyVector(new Vector3(0f, 0f, 0f), new Vector3(2f, 4f, -2f), 0.25f);
            Assert.Equal(0.5f, v.x, 1e-4f); Assert.Equal(1f, v.y, 1e-4f); Assert.Equal(-0.5f, v.z, 1e-4f);

            var a = new Quaternion(0f, 0f, 0f, 1f);
            // 90 deg about Y, and the same rotation with every component negated.
            float h = (float)Math.Sqrt(0.5);
            var b = new Quaternion(0f, h, 0f, h);
            var bNeg = new Quaternion(0f, -h, 0f, -h);
            Quaternion mid = GhostPlaybackLogic.NlerpCanopyRotation(a, b, 0.5f);
            Quaternion midNeg = GhostPlaybackLogic.NlerpCanopyRotation(a, bNeg, 0.5f);
            // 45 deg about Y either way: w = cos(22.5 deg).
            Assert.Equal(Math.Cos(Math.PI / 8), Math.Abs(mid.w), 3);
            Assert.Equal(Math.Abs(mid.w), Math.Abs(midNeg.w), 1e-4f);
            Assert.Equal(Math.Abs(mid.y), Math.Abs(midNeg.y), 1e-4f);
            Assert.Equal(1.0, mid.x * mid.x + mid.y * mid.y + mid.z * mid.z + mid.w * mid.w, 4);
        }

        // ----- start seeds -----

        [Fact]
        public void AnEventAfterTheTrajectoryStart_Grows()
        {
            Assert.True(GhostPlaybackLogic.ShouldGrowCanopyFromEvent(100.5, 100.0));
            Assert.True(GhostPlaybackLogic.ShouldGrowCanopyFromEvent(100.5, double.NaN));
        }

        [Fact]
        public void AStartSeed_OrAnEventWithNoUt_ShowsTheEnd()
        {
            // The recorder writes the start seeds of an already open chute at the trajectory's start.
            Assert.False(GhostPlaybackLogic.ShouldGrowCanopyFromEvent(100.0, 100.0));
            Assert.False(GhostPlaybackLogic.ShouldGrowCanopyFromEvent(99.0, 100.0));
            // The snapshot baseline passes no UT.
            Assert.False(GhostPlaybackLogic.ShouldGrowCanopyFromEvent(double.NaN, 100.0));
        }

        [Fact]
        public void TheFloor_IsTheLaterOfTheStartAndTheFirstPoint()
        {
            var rec = new Recording { ExplicitStartUT = 50.0 };
            rec.Points.Add(new TrajectoryPoint { ut = 100.0 });
            rec.Points.Add(new TrajectoryPoint { ut = 110.0 });
            Assert.Equal(100.0, GhostPlaybackLogic.ResolveParachuteGrowthFloorUT(rec));

            var noPoints = new Recording { ExplicitStartUT = 70.0 };
            Assert.Equal(70.0, GhostPlaybackLogic.ResolveParachuteGrowthFloorUT(noPoints));
            Assert.True(double.IsNaN(GhostPlaybackLogic.ResolveParachuteGrowthFloorUT(null)));
        }

        // ----- spread ease -----

        [Fact]
        public void Spread_EasesFromAThirdToFullOverTheFullClip()
        {
            // Stock: spread / (3 - 2 * normalizedTime) while the full clip plays.
            Assert.Equal(28f / 3f, GhostPlaybackLogic.ResolveCanopySpreadDeg(7f, 4, CanopyPoseStage.Deployed, 0f), 1e-4f);
            Assert.Equal(14f, GhostPlaybackLogic.ResolveCanopySpreadDeg(7f, 4, CanopyPoseStage.Deployed, 0.5f), 1e-4f);
            Assert.Equal(28f, GhostPlaybackLogic.ResolveCanopySpreadDeg(7f, 4, CanopyPoseStage.Deployed, 1f), 1e-4f);
            Assert.Equal(28f, GhostPlaybackLogic.ResolveCanopySpreadDeg(7f, 4, CanopyPoseStage.Deployed), 1e-4f);
            // The semi third does not ease.
            Assert.Equal(28f / 3f, GhostPlaybackLogic.ResolveCanopySpreadDeg(7f, 4, CanopyPoseStage.SemiDeployed, 0.2f), 1e-4f);
        }

        // ----- the growth state machine, headless -----

        private static CanopyGrowthCurve Curve(float seconds)
        {
            int n = GhostPlaybackLogic.CanopyGrowthSegments + 1;
            var c = new CanopyGrowthCurve
            {
                durationSeconds = seconds,
                scale = new Vector3[n],
                pos = new Vector3[n],
                rot = new Quaternion[n]
            };
            for (int k = 0; k < n; k++)
            {
                float s = (float)k / (n - 1);
                c.scale[k] = new Vector3(s, s, s);
                c.rot[k] = new Quaternion(0f, 0f, 0f, 1f);
            }
            return c;
        }

        private static ParachuteGhostInfo Info()
            => new ParachuteGhostInfo
            {
                partPersistentId = 4242,
                semiGrowth = Curve(1.2f),
                deployedGrowth = Curve(4f),
                growthStage = CanopyPoseStage.Stowed
            };

        [Fact]
        public void ARecordedEvent_ArmsTheStage_AndTheUpdateRunsItOut()
        {
            var state = new GhostPlaybackState { vesselName = "Chute", parachuteGrowthFloorUT = 100.0 };
            ParachuteGhostInfo info = Info();

            Assert.True(GhostPlaybackLogic.TryBeginCanopyGrowth(state, info, CanopyPoseStage.Deployed, 102.0));
            Assert.Equal(CanopyPoseStage.Deployed, info.growthStage);
            Assert.Equal(102.0, info.growthStartUT);
            Assert.Contains(logLines, l => l.Contains("[GhostVisual]") && l.Contains("Canopy growth armed")
                && l.Contains("stage=Deployed") && l.Contains("duration=4s"));

            Assert.True(GhostPlaybackLogic.AdvanceCanopyGrowth(info, 103.0));
            Assert.Equal(0.25f, info.growthProgress, 1e-4f);
            Assert.True(GhostPlaybackLogic.AdvanceCanopyGrowth(info, 103.0));
            Assert.Equal(0.25f, info.growthProgress, 1e-4f);

            Assert.False(GhostPlaybackLogic.AdvanceCanopyGrowth(info, 106.0));
            Assert.Equal(CanopyPoseStage.Stowed, info.growthStage);
            Assert.Equal(1f, info.growthProgress);
            Assert.True(double.IsNaN(info.growthStartUT));
        }

        [Fact]
        public void AStartSeed_DoesNotArm()
        {
            var state = new GhostPlaybackState { parachuteGrowthFloorUT = 100.0 };
            ParachuteGhostInfo info = Info();
            Assert.False(GhostPlaybackLogic.TryBeginCanopyGrowth(state, info, CanopyPoseStage.Deployed, 100.0));
            Assert.Equal(CanopyPoseStage.Stowed, info.growthStage);
            Assert.False(GhostPlaybackLogic.TryBeginCanopyGrowth(state, info, CanopyPoseStage.SemiDeployed, double.NaN));
            Assert.Equal(CanopyPoseStage.Stowed, info.growthStage);
        }

        [Fact]
        public void AStageWithNoSampledClip_DoesNotArm_AndStopsAnEarlierStage()
        {
            var state = new GhostPlaybackState { parachuteGrowthFloorUT = 0.0 };
            ParachuteGhostInfo info = Info();
            Assert.True(GhostPlaybackLogic.TryBeginCanopyGrowth(state, info, CanopyPoseStage.SemiDeployed, 10.0));
            info.deployedGrowth = null;
            Assert.False(GhostPlaybackLogic.TryBeginCanopyGrowth(state, info, CanopyPoseStage.Deployed, 10.5));
            Assert.Equal(CanopyPoseStage.Stowed, info.growthStage);

            info.deployedGrowth = Curve(float.NaN);
            Assert.False(GhostPlaybackLogic.TryBeginCanopyGrowth(state, info, CanopyPoseStage.Deployed, 10.5));
        }

        [Fact]
        public void TheFullStage_ReplacesTheSemiStage()
        {
            var state = new GhostPlaybackState { parachuteGrowthFloorUT = 0.0 };
            ParachuteGhostInfo info = Info();
            Assert.True(GhostPlaybackLogic.TryBeginCanopyGrowth(state, info, CanopyPoseStage.SemiDeployed, 10.0));
            Assert.True(GhostPlaybackLogic.TryBeginCanopyGrowth(state, info, CanopyPoseStage.Deployed, 11.3));
            Assert.Equal(CanopyPoseStage.Deployed, info.growthStage);
            Assert.True(GhostPlaybackLogic.AdvanceCanopyGrowth(info, 12.3));
            Assert.Equal(0.25f, info.growthProgress, 1e-4f);
        }

        [Fact]
        public void StopCanopyGrowth_ClearsTheStage()
        {
            var state = new GhostPlaybackState { parachuteGrowthFloorUT = 0.0 };
            ParachuteGhostInfo info = Info();
            GhostPlaybackLogic.TryBeginCanopyGrowth(state, info, CanopyPoseStage.SemiDeployed, 10.0);
            GhostPlaybackLogic.StopCanopyGrowth(info);
            Assert.Equal(CanopyPoseStage.Stowed, info.growthStage);
            Assert.False(GhostPlaybackLogic.AdvanceCanopyGrowth(info, 10.5));
        }

        [Fact]
        public void SettleSeconds_IsTheLongerStage_NeverUnderTheFloor()
        {
            ParachuteGhostInfo info = Info();
            Assert.Equal(4.0, GhostPlaybackLogic.ParachuteSettleSeconds(info, 3.0), 4);
            Assert.Equal(5.0, GhostPlaybackLogic.ParachuteSettleSeconds(info, 5.0), 4);
            info.deployedGrowth = Curve(9f);
            Assert.Equal(9.0, GhostPlaybackLogic.ParachuteSettleSeconds(info, 3.0), 4);
            Assert.Equal(3.0, GhostPlaybackLogic.ParachuteSettleSeconds(null, 3.0), 4);
            Assert.Equal(3.0, GhostPlaybackLogic.ParachuteSettleSeconds(new ParachuteGhostInfo(), 3.0), 4);
        }
    }
}
