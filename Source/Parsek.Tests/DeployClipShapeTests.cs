using System;
using System.Collections.Generic;
using Parsek;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The deploy clip shape (todo GHOST-DEPLOY-MOTION-TIMING item 2): dense samples reduced to
    /// keys, the in-between pose blended along them, rotations past 180 degrees kept, and the
    /// colour-only deploy clip end-marked. Headless: every helper here is managed math.
    /// </summary>
    [Collection("Sequential")]
    public class DeployClipShapeTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public DeployClipShapeTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
        }

        private static void Near(double expected, double actual, int precision)
            => Assert.Equal(expected, actual, precision);

        private static Quaternion YawDeg(double deg)
        {
            double half = deg * Math.PI / 360.0;
            return new Quaternion(0f, (float)Math.Sin(half), 0f, (float)Math.Cos(half));
        }

        /// <summary>Signed yaw in degrees of a pure Y rotation, unwrapped near <paramref name="near"/>.</summary>
        private static double YawOf(Quaternion q, double near)
        {
            double deg = 2.0 * Math.Atan2(q.y, q.w) * 180.0 / Math.PI;
            while (deg - near > 180.0) deg -= 360.0;
            while (near - deg > 180.0) deg += 360.0;
            return deg;
        }

        /// <summary>Builds one track's dense arrays from a pose function of the fraction.</summary>
        private static void Dense(int intervals, Func<float, Vector3> pos, Func<float, Quaternion> rot,
            Func<float, Vector3> scale, out Vector3[] p, out Quaternion[] q, out Vector3[] s)
        {
            p = new Vector3[intervals + 1];
            q = new Quaternion[intervals + 1];
            s = new Vector3[intervals + 1];
            for (int k = 0; k <= intervals; k++)
            {
                float f = (float)k / intervals;
                p[k] = pos(f);
                q[k] = rot(f);
                s[k] = scale(f);
            }
        }

        /// <summary>Reduces one dense track to keys and returns it as a shaped transform state.</summary>
        private static DeployableTransformState Shape(int intervals, Vector3[] p, Quaternion[] q, Vector3[] s,
            out int[] keys)
        {
            keys = GhostPlaybackLogic.SelectDeployCurveKeys(
                new[] { p }, new[] { q }, new[] { s },
                new[] { GhostPlaybackLogic.DeployCurvePositionToleranceMeters },
                GhostPlaybackLogic.DeployCurveRotationToleranceDeg,
                GhostPlaybackLogic.DeployCurveScaleTolerance,
                GhostPlaybackLogic.MaxDeployCurveKeySpan);
            var ts = new DeployableTransformState
            {
                stowedPos = p[0], stowedRot = q[0], stowedScale = s[0],
                deployedPos = p[intervals], deployedRot = q[intervals], deployedScale = s[intervals],
                curveFractions = new float[keys.Length],
                curvePos = new Vector3[keys.Length],
                curveRot = new Quaternion[keys.Length],
                curveScale = new Vector3[keys.Length],
            };
            for (int k = 0; k < keys.Length; k++)
            {
                ts.curveFractions[k] = (float)keys[k] / intervals;
                ts.curvePos[k] = p[keys[k]];
                ts.curveRot[k] = q[keys[k]];
                ts.curveScale[k] = s[keys[k]];
            }
            return ts;
        }

        [Theory]
        [InlineData(1f, 30)]
        [InlineData(0.25f, 24)]
        [InlineData(4f, 120)]
        [InlineData(30f, 180)]
        [InlineData(0f, 90)] // unreadable clip -> the 3 s default
        public void DenseIntervals_FollowTheClipLength(float clip, int expected)
        {
            Assert.Equal(expected, GhostPlaybackLogic.ResolveDeployCurveDenseIntervals(clip));
        }

        [Fact]
        public void SlerpShortPath_EndsAndMiddle()
        {
            Quaternion a = YawDeg(0), b = YawDeg(90);
            Assert.Equal(0.0, YawOf(GhostPlaybackLogic.SlerpShortPath(a, b, 0f), 0), 3);
            Assert.Equal(90.0, YawOf(GhostPlaybackLogic.SlerpShortPath(a, b, 1f), 90), 3);
            Assert.Equal(45.0, YawOf(GhostPlaybackLogic.SlerpShortPath(a, b, 0.5f), 45), 3);
            // A sign-flipped twin of b is the same rotation: still the short way.
            var bNeg = new Quaternion(-b.x, -b.y, -b.z, -b.w);
            Assert.Equal(45.0, YawOf(GhostPlaybackLogic.SlerpShortPath(a, bNeg, 0.5f), 45), 3);
            Near(90f, GhostPlaybackLogic.QuaternionAngleDeg(a, bNeg), 3);
        }

        [Fact]
        public void StraightClip_KeepsOnlyItsEnds()
        {
            int n = 24;
            Dense(n, f => new Vector3(0f, f * 2f, 0f), f => YawDeg(40 * f), f => Vector3.one,
                out var p, out var q, out var s);
            Shape(n, p, q, s, out int[] keys);
            Assert.Equal(new[] { 0, n }, keys);
        }

        [Fact]
        public void LongStraightClip_IsCutAtTheSpanCap()
        {
            int n = 180;
            Dense(n, f => new Vector3(f, 0f, 0f), f => Quaternion.identity, f => Vector3.one,
                out var p, out var q, out var s);
            Shape(n, p, q, s, out int[] keys);
            Assert.Equal(0, keys[0]);
            Assert.Equal(n, keys[keys.Length - 1]);
            for (int k = 1; k < keys.Length; k++)
                Assert.True(keys[k] - keys[k - 1] <= GhostPlaybackLogic.MaxDeployCurveKeySpan);
        }

        [Fact]
        public void EasedClip_FollowsTheEaseNotTheLine()
        {
            int n = 60;
            Func<float, float> ease = f => f * f * (3f - 2f * f); // smoothstep
            Dense(n, f => new Vector3(0f, 0f, ease(f)), f => Quaternion.identity, f => Vector3.one,
                out var p, out var q, out var s);
            DeployableTransformState ts = Shape(n, p, q, s, out int[] keys);
            Assert.True(keys.Length > 2, "an eased clip needs inner keys");

            // Every dense sample is reproduced within the tolerance.
            for (int k = 0; k <= n; k++)
            {
                GhostPlaybackLogic.EvaluateDeployablePose(ts, (float)k / n, out Vector3 pos, out _, out _);
                Assert.True(Math.Abs(pos.z - p[k].z) <= GhostPlaybackLogic.DeployCurvePositionToleranceMeters + 1e-6,
                    $"k={k} pos={pos.z} want={p[k].z}");
            }
            // At 10 % the eased part has moved 2.8 %, the old straight blend 10 %.
            GhostPlaybackLogic.EvaluateDeployablePose(ts, 0.1f, out Vector3 early, out _, out _);
            Assert.InRange(early.z, 0.025f, 0.032f);
        }

        [Fact]
        public void HoldThenMove_StaysStillUntilTheClipMoves()
        {
            // commDish: still for the first part of the clip, then turns.
            int n = 60;
            Dense(n, f => Vector3.zero, f => YawDeg(f < 0.4f ? 0 : 120 * (f - 0.4f) / 0.6f), f => Vector3.one,
                out var p, out var q, out var s);
            DeployableTransformState ts = Shape(n, p, q, s, out _);
            GhostPlaybackLogic.EvaluateDeployablePose(ts, 0.3f, out _, out Quaternion held, out _);
            Assert.Equal(0.0, YawOf(held, 0), 1);
            GhostPlaybackLogic.EvaluateDeployablePose(ts, 0.7f, out _, out Quaternion moving, out _);
            Assert.Equal(60.0, YawOf(moving, 60), 1);
        }

        [Theory]
        [InlineData(330.0)] // OX10C / SP10C fan fold
        [InlineData(196.0)] // HighGainAntenna
        [InlineData(528.0)] // MiniDrill bit spin
        public void TurnPast180_GoesTheRealWayRound(double total)
        {
            int n = 90;
            Dense(n, f => Vector3.zero, f => YawDeg(total * f), f => Vector3.one,
                out var p, out var q, out var s);
            DeployableTransformState ts = Shape(n, p, q, s, out int[] keys);
            for (int k = 1; k < keys.Length; k++)
                Assert.True(GhostPlaybackLogic.QuaternionAngleDeg(q[keys[k - 1]], q[keys[k]])
                    <= GhostPlaybackLogic.MaxDeployCurveKeyStepDeg + 1e-3);

            // Walk the fraction and unwrap: the accumulated turn is the clip's, not the short way.
            double prev = 0.0;
            for (int i = 1; i <= 100; i++)
            {
                GhostPlaybackLogic.EvaluateDeployablePose(ts, i / 100f, out _, out Quaternion r, out _);
                double yaw = YawOf(r, prev);
                Assert.True(yaw >= prev - 1e-3, $"turn reversed at {i}%: {yaw} after {prev}");
                prev = yaw;
            }
            Assert.Equal(total, prev, 1);
            GhostPlaybackLogic.EvaluateDeployablePose(ts, 0.5f, out _, out Quaternion mid, out _);
            Assert.Equal(total / 2.0, YawOf(mid, total / 2.0), 1);
        }

        [Fact]
        public void OutAndBack_MovesInBetweenAndReturns()
        {
            // An airlock's inner scale: rest at both ends, out in the middle.
            int n = 30;
            Dense(n, f => Vector3.zero, f => Quaternion.identity,
                f => Vector3.one * (1f + 2f * (float)Math.Sin(Math.PI * f)),
                out var p, out var q, out var s);
            DeployableTransformState ts = Shape(n, p, q, s, out int[] keys);
            Assert.True(keys.Length > 2);
            GhostPlaybackLogic.EvaluateDeployablePose(ts, 0.5f, out _, out _, out Vector3 mid);
            Assert.InRange(mid.x, 2.99f, 3.01f);
            GhostPlaybackLogic.EvaluateDeployablePose(ts, 1f, out _, out _, out Vector3 end);
            Near(1f, end.x, 4);
        }

        [Fact]
        public void StepInTheClip_IsKeptSharp()
        {
            // An airlock end cap: a jump within one dense interval at 40 %.
            int n = 60;
            Dense(n, f => new Vector3(0f, f < 0.4f ? 0.12f : 0.91f, 0f), f => Quaternion.identity, f => Vector3.one,
                out var p, out var q, out var s);
            DeployableTransformState ts = Shape(n, p, q, s, out _);
            GhostPlaybackLogic.EvaluateDeployablePose(ts, 0.35f, out Vector3 before, out _, out _);
            GhostPlaybackLogic.EvaluateDeployablePose(ts, 0.45f, out Vector3 after, out _, out _);
            Near(0.12f, before.y, 4);
            Near(0.91f, after.y, 4);
        }

        [Fact]
        public void FindSegment_ClampsAndSplits()
        {
            var keys = new[] { 0f, 0.25f, 1f };
            Assert.Equal(0, GhostPlaybackLogic.FindDeployCurveSegment(keys, -0.5f, out float u0));
            Assert.Equal(0f, u0);
            Assert.Equal(0, GhostPlaybackLogic.FindDeployCurveSegment(keys, 0.125f, out float u1));
            Near(0.5f, u1, 5);
            Assert.Equal(1, GhostPlaybackLogic.FindDeployCurveSegment(keys, 0.25f, out float u2));
            Near(0f, u2, 5);
            Assert.Equal(1, GhostPlaybackLogic.FindDeployCurveSegment(keys, 0.625f, out float u3));
            Near(0.5f, u3, 5);
            Assert.Equal(1, GhostPlaybackLogic.FindDeployCurveSegment(keys, 2f, out float u4));
            Assert.Equal(1f, u4);
        }

        [Fact]
        public void NoShape_IsTheStraightBlendOfTheEnds()
        {
            var ts = new DeployableTransformState
            {
                stowedPos = Vector3.zero, deployedPos = new Vector3(2f, 0f, 0f),
                stowedRot = YawDeg(0), deployedRot = YawDeg(80),
                stowedScale = Vector3.one, deployedScale = Vector3.one * 3f,
            };
            Assert.False(GhostPlaybackLogic.HasDeployCurve(ts));
            GhostPlaybackLogic.EvaluateDeployablePose(ts, 0.25f, out Vector3 pos, out Quaternion rot, out Vector3 scale);
            Near(0.5f, pos.x, 5);
            Assert.Equal(20.0, YawOf(rot, 20), 3);
            Near(1.5f, scale.x, 5);
        }

        [Fact]
        public void MismatchedShapeArrays_AreIgnored()
        {
            var ts = new DeployableTransformState
            {
                curveFractions = new[] { 0f, 1f },
                curvePos = new Vector3[1],
                curveRot = new Quaternion[2],
                curveScale = new Vector3[2],
            };
            Assert.False(GhostPlaybackLogic.HasDeployCurve(ts));
        }

        [Fact]
        public void ColorOnlyDeployInfo_IsEndMarked()
        {
            // ReStock SurfaceScanner 'screenon': the colour plays over [event - clip, event].
            DeployableGhostInfo info = GhostVisualBuilder.CreateColorOnlyDeployableInfo(100000u, "restock-scanner", 2f);
            Assert.True(GhostPlaybackLogic.IsEndMarkedDeployable(info));
            Assert.Equal(2.0, info.extendMotionSeconds, 6);
            Assert.Equal(2.0, info.retractMotionSeconds, 6);
            Assert.Contains(logLines, l => l.Contains("[GhostVisual]") && l.Contains("AnimateGenericColor")
                && l.Contains("event marks the end of the motion"));
        }
    }
}
