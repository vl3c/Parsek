using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// P9 Y6 ghost water splash (design-part-ghost-parity.md G.10): the pure rules in
    /// GhostPlaybackLogic.Splash.cs, the per-ghost evaluation over a fake world, the formatters,
    /// the stock call seam and the wiring source gates.
    /// </summary>
    [Collection("Sequential")]
    public class GhostSplashTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public GhostSplashTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            GhostTransientFxRecord.Disarm();
        }

        public void Dispose()
        {
            GhostTransientFxRecord.Disarm();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        #region Owner defaults

        [Fact]
        public void OwnerDefaults_AreTheInterimAnswers()
        {
            // Q1 (b), owner ruling 2026-11-28 (SCR-1): the splash replaces the explosion in water;
            // Q3 (a): no splash on rails warp; Q2 (a): flight only.
            Assert.True(GhostPlaybackLogic.GhostSplashReplacesWaterDeathExplosion);
            Assert.True(GhostPlaybackLogic.ShouldReplaceExplosionWithSplash(true));
            Assert.False(GhostPlaybackLogic.ShouldReplaceExplosionWithSplash(false));
            Assert.False(GhostPlaybackLogic.GhostSplashOnRailsWarp);
            Assert.Null(GhostPlaybackLogic.ResolveGhostSplashSceneGate(GhostSplashScene.Flight));
            Assert.Equal("ksc-scene", GhostPlaybackLogic.ResolveGhostSplashSceneGate(GhostSplashScene.SpaceCenter));
            Assert.Equal("tracking-station", GhostPlaybackLogic.ResolveGhostSplashSceneGate(GhostSplashScene.TrackingStation));
            Assert.Equal("other-scene", GhostPlaybackLogic.ResolveGhostSplashSceneGate(GhostSplashScene.Other));
        }

        [Fact]
        public void LogGhostSplashSceneSkip_SpaceCenter_LogsTheReasonOnce()
        {
            GhostPlaybackLogic.LogGhostSplashSceneSkip(GhostSplashScene.SpaceCenter);
            GhostPlaybackLogic.LogGhostSplashSceneSkip(GhostSplashScene.Flight);
            Assert.Single(logLines, l => l.Contains("[SplashFx]") && l.Contains("Ghost splash gate: scene=SpaceCenter reason=ksc-scene"));
            Assert.DoesNotContain(logLines, l => l.Contains("scene=Flight"));
            Assert.DoesNotContain(logLines, l => l.Contains("Ghost splash: "));
        }

        [Fact]
        public void LogGhostSplashSceneSkip_TrackingStation_LogsItsReason()
        {
            GhostPlaybackLogic.LogGhostSplashSceneSkip(GhostSplashScene.TrackingStation);
            Assert.Contains(logLines, l => l.Contains("[SplashFx]") && l.Contains("reason=tracking-station"));
        }

        #endregion

        #region Gates

        [Fact]
        public void ShouldEvaluateGhostSplash_ReasonsInOrder()
        {
            var f = GhostSplashScene.Flight;
            Assert.Null(GhostPlaybackLogic.ShouldEvaluateGhostSplash(f, false, true, false, false));
            Assert.Equal("fx-suppressed", GhostPlaybackLogic.ShouldEvaluateGhostSplash(f, true, false, true, true));
            Assert.Equal("no-transient-effects", GhostPlaybackLogic.ShouldEvaluateGhostSplash(f, false, false, true, true));
            Assert.Equal("ksc-scene", GhostPlaybackLogic.ShouldEvaluateGhostSplash(GhostSplashScene.SpaceCenter, false, true, true, true));
            Assert.Equal("rails-warp", GhostPlaybackLogic.ShouldEvaluateGhostSplash(f, false, true, true, true));
            Assert.Equal("paused", GhostPlaybackLogic.ShouldEvaluateGhostSplash(f, false, true, true, false));
        }

        [Fact]
        public void ResolveSplashFrameMode_FirstBackwardJumpHoldStep()
        {
            const double max = 0.5;
            Assert.Equal(GhostSplashFrameMode.ReseedFirst, GhostPlaybackLogic.ResolveSplashFrameMode(double.NaN, 100.0, max));
            Assert.Equal(GhostSplashFrameMode.ReseedBackward, GhostPlaybackLogic.ResolveSplashFrameMode(100.0, 99.99, max));
            Assert.Equal(GhostSplashFrameMode.ReseedJump, GhostPlaybackLogic.ResolveSplashFrameMode(100.0, 100.51, max));
            Assert.Equal(GhostSplashFrameMode.Step, GhostPlaybackLogic.ResolveSplashFrameMode(100.0, 100.5, max));
            Assert.Equal(GhostSplashFrameMode.Step, GhostPlaybackLogic.ResolveSplashFrameMode(100.0, 100.02, max));
            Assert.Equal(GhostSplashFrameMode.Hold, GhostPlaybackLogic.ResolveSplashFrameMode(100.0, 100.0, max));
            Assert.Equal(GhostSplashFrameMode.Hold, GhostPlaybackLogic.ResolveSplashFrameMode(100.0, double.NaN, max));
            Assert.True(GhostPlaybackLogic.IsSplashReseed(GhostSplashFrameMode.ReseedJump));
            Assert.False(GhostPlaybackLogic.IsSplashReseed(GhostSplashFrameMode.Step));
            Assert.Equal("reseed-jump", GhostPlaybackLogic.SplashReseedReason(GhostSplashFrameMode.ReseedJump));
            Assert.Equal(0.5, GhostPlayback.SplashMaxStepSeconds);
        }

        [Fact]
        public void ClassifySplashBand_EdgesAndNaN()
        {
            // extent 5: band [-5, 5 + 50 + speed * 0.5].
            Assert.Equal(GhostSplashBand.In, GhostPlaybackLogic.ClassifySplashBand(55.0, 5.0, 0.0));
            Assert.Equal(GhostSplashBand.Above, GhostPlaybackLogic.ClassifySplashBand(55.001, 5.0, 0.0));
            Assert.Equal(GhostSplashBand.In, GhostPlaybackLogic.ClassifySplashBand(105.0, 5.0, 100.0));
            Assert.Equal(GhostSplashBand.Above, GhostPlaybackLogic.ClassifySplashBand(105.01, 5.0, 100.0));
            Assert.Equal(GhostSplashBand.In, GhostPlaybackLogic.ClassifySplashBand(-5.0, 5.0, 0.0));
            Assert.Equal(GhostSplashBand.Below, GhostPlaybackLogic.ClassifySplashBand(-5.01, 5.0, 0.0));
            Assert.Equal(GhostSplashBand.Unknown, GhostPlaybackLogic.ClassifySplashBand(double.NaN, 5.0, 0.0));
            Assert.Equal(GhostSplashBand.Unknown, GhostPlaybackLogic.ClassifySplashBand(10.0, double.NaN, 0.0));
            // A NaN or negative speed adds no lead.
            Assert.Equal(GhostSplashBand.Above, GhostPlaybackLogic.ClassifySplashBand(56.0, 5.0, double.NaN));
            Assert.Equal(GhostSplashBand.Above, GhostPlaybackLogic.ClassifySplashBand(56.0, 5.0, -100.0));
            Assert.Equal(GhostSplashBand.In, GhostPlaybackLogic.ClassifySplashBand(0.0, 0.0, 0.0));
        }

        [Fact]
        public void DeepestBoxCornerAltitude_MatchesBruteForceEightCorners()
        {
            var rng = new System.Random(20261128);
            for (int trial = 0; trial < 200; trial++)
            {
                double[,] r = RandomRotation(rng);
                double scale = 0.5 + rng.NextDouble() * 2.0;
                var size = new Vector3((float)(0.2 + rng.NextDouble() * 5), (float)(0.2 + rng.NextDouble() * 5),
                    (float)(0.2 + rng.NextDouble() * 5));
                double[] up = RandomUnit(rng);
                double centreAlt = rng.NextDouble() * 20 - 10;

                // Brute force: the 8 corners' offsets along up (flat approximation, metres).
                double min = double.MaxValue;
                for (int sx = -1; sx <= 1; sx += 2)
                for (int sy = -1; sy <= 1; sy += 2)
                for (int sz = -1; sz <= 1; sz += 2)
                {
                    double along = 0;
                    double[] s = { sx * 0.5 * size.x, sy * 0.5 * size.y, sz * 0.5 * size.z };
                    for (int axis = 0; axis < 3; axis++)
                        for (int k = 0; k < 3; k++)
                            along += up[k] * r[k, axis] * scale * s[axis];
                    min = Math.Min(min, centreAlt + along);
                }

                double DotAxis(int axis) => (up[0] * r[0, axis] + up[1] * r[1, axis] + up[2] * r[2, axis]) * scale;
                double fast = GhostPlaybackLogic.DeepestBoxCornerAltitude(
                    centreAlt, DotAxis(0), DotAxis(1), DotAxis(2), size);
                Assert.Equal(min, fast, 4);
            }
        }

        [Fact]
        public void DeepestBoxCornerAltitude_AxisAligned()
        {
            // Up along the part's Y: the deepest corner is half the box height below the centre.
            Assert.Equal(1.0, GhostPlaybackLogic.DeepestBoxCornerAltitude(2.0, 0, 1, 0, new Vector3(4f, 2f, 6f)), 6);
        }

        [Fact]
        public void ResolveSplashEdge_DryToWetOnceWetQuietReArmsOnlyClearOfTheWater()
        {
            const double rearm = 0.5;
            Assert.True(GhostPlaybackLogic.ResolveSplashEdge(false, -0.1, 0.0, rearm, out bool c1));
            Assert.True(c1);
            Assert.True(GhostPlaybackLogic.ResolveSplashEdge(true, -0.5, 0.0, rearm, out bool c2));
            Assert.False(c2);
            // Wet stays wet just above the datum (the hysteresis), goes dry clear of it.
            Assert.True(GhostPlaybackLogic.ResolveSplashEdge(true, 0.2, 0.0, rearm, out bool c3));
            Assert.False(c3);
            Assert.True(GhostPlaybackLogic.ResolveSplashEdge(true, 0.5, 0.0, rearm, out bool c3b));
            Assert.False(GhostPlaybackLogic.ResolveSplashEdge(true, 0.51, 0.0, rearm, out bool c3c));
            Assert.False(c3b || c3c);
            Assert.True(GhostPlaybackLogic.ResolveSplashEdge(false, 0.0, 0.0, rearm, out bool c4));
            Assert.True(c4);
            // The end margin: 0.8 m above the datum is wet within a 1 m margin, dry without one.
            Assert.False(GhostPlaybackLogic.ResolveSplashEdge(false, 0.8, 0.0, rearm, out bool c5));
            Assert.False(c5);
            Assert.True(GhostPlaybackLogic.ResolveSplashEdge(false, 0.8, 1.0, rearm, out bool c6));
            Assert.True(c6);
            // NaN keeps the flag.
            Assert.True(GhostPlaybackLogic.ResolveSplashEdge(true, double.NaN, 0.0, rearm, out bool c7));
            Assert.False(c7);
        }

        [Fact]
        public void SplashRearmClearance_HalfAMetreOrAQuarterOfThePart()
        {
            Assert.Equal(0.5, GhostPlaybackLogic.SplashRearmClearance(1f));
            Assert.Equal(0.5, GhostPlaybackLogic.SplashRearmClearance(2f));
            Assert.Equal(1.25, GhostPlaybackLogic.SplashRearmClearance(5f), 6);
            Assert.Equal(0.5, GhostPlaybackLogic.SplashRearmClearance(float.NaN));
            Assert.Equal(0.5, GhostPlaybackLogic.SplashRearmClearance(0f));
        }

        [Fact]
        public void ResolveSplashReseedWet_TheClearance_AndTheEndMarginOnAFirstEvaluationOnly()
        {
            Assert.True(GhostPlaybackLogic.ResolveSplashReseedWet(false, 0.4, 0.5, 1.0, true));
            Assert.True(GhostPlaybackLogic.ResolveSplashReseedWet(false, 0.9, 0.5, 1.0, true));
            Assert.False(GhostPlaybackLogic.ResolveSplashReseedWet(true, 1.1, 0.5, 1.0, true));
            Assert.True(GhostPlaybackLogic.ResolveSplashReseedWet(false, 2.0, 0.5, 2.5, true));
            Assert.True(GhostPlaybackLogic.ResolveSplashReseedWet(true, double.NaN, 0.5, 1.0, true));
            // A jump or a backward step: the clearance only, so a diving ghost stays armed.
            Assert.True(GhostPlaybackLogic.ResolveSplashReseedWet(false, 0.4, 0.5, 25.0, false));
            Assert.False(GhostPlaybackLogic.ResolveSplashReseedWet(false, 20.0, 0.5, 25.0, false));
        }

        [Fact]
        public void Evaluate_AFastDiveReseededAboveTheSea_StillSplashes()
        {
            // A 250 m/s dive reseeding 20 m up after a rails warp exit (ReseedJump): the end margin
            // (25 m) must not seed it wet, so the next step into the water fires.
            var info = MakeInfo(1);
            var world = new FakeWorld();
            uint pid = info.parts[0].pid;
            int frame = 0;
            var fired = new List<GhostSplashFiring>();
            var refused = new GhostSplashRefusals();
            world.deepest[pid] = 20.0;
            Evaluate(info, world, GhostSplashFrameMode.ReseedJump, ref frame, fired, ref refused, Fast(250f, 250f));
            Assert.False(info.parts[0].wet);
            world.deepest[pid] = -1.0;
            Assert.Equal(1, Evaluate(info, world, GhostSplashFrameMode.Step, ref frame, fired, ref refused, Fast(250f, 250f)));

            // The same pose on a first evaluation (a seam's successor row) seeds wet.
            var seam = MakeInfo(1);
            var w2 = new FakeWorld();
            w2.deepest[seam.parts[0].pid] = 20.0;
            Evaluate(seam, w2, GhostSplashFrameMode.ReseedFirst, ref frame, fired, ref refused, Fast(250f, 250f));
            Assert.True(seam.parts[0].wet);
        }

        [Fact]
        public void JudgeWaterDeaths_AFastCrashFiveMetresUpIsWetWithTheDescentMargin()
        {
            var info = MakeInfo(1);
            var world = new FakeWorld();
            world.deepest[info.parts[0].pid] = 5.0;
            var into = new HashSet<uint>();
            Assert.Equal(0, GhostPlaybackLogic.JudgeWaterDeaths(world, info, null, true,
                GhostPlaybackLogic.SplashEndMargin(double.NaN), into));
            Assert.Equal(1, GhostPlaybackLogic.JudgeWaterDeaths(world, info, null, true,
                GhostPlaybackLogic.SplashEndMargin(100.0), into));
        }

        [Fact]
        public void EstimateSplashDescentFromPoints_TheLastAltitudeStep()
        {
            var pts = new List<TrajectoryPoint>
            {
                new TrajectoryPoint { ut = 10, altitude = 300, bodyName = "Kerbin" },
                new TrajectoryPoint { ut = 11, altitude = 200, bodyName = "Kerbin" },
                new TrajectoryPoint { ut = 13, altitude = 20, bodyName = "Kerbin" },
            };
            Assert.Equal(90.0, GhostPlaybackLogic.EstimateSplashDescentFromPoints(pts, null, double.MaxValue), 6);
            Assert.Equal(100.0, GhostPlaybackLogic.EstimateSplashDescentFromPoints(pts, null, 12.0), 6);
            Assert.True(double.IsNaN(GhostPlaybackLogic.EstimateSplashDescentFromPoints(pts, null, 10.5)));
            Assert.True(double.IsNaN(GhostPlaybackLogic.EstimateSplashDescentFromPoints(pts.GetRange(0, 1), null, 20)));
            // A Relative section's altitude is an anchor-local offset: no estimate from it.
            var rel = new List<TrackSection> { new TrackSection { referenceFrame = ReferenceFrame.Relative, startUT = 12, endUT = 14 } };
            Assert.True(double.IsNaN(GhostPlaybackLogic.EstimateSplashDescentFromPoints(pts, rel, double.MaxValue)));
            pts[2] = new TrajectoryPoint { ut = 13, altitude = 20, bodyName = "Mun" };
            Assert.True(double.IsNaN(GhostPlaybackLogic.EstimateSplashDescentFromPoints(pts, null, double.MaxValue)));
        }

        [Fact]
        public void FormatKscEndingLine_ExplosionOrNothingInTheWater()
        {
            Assert.Equal("Explosion for ghost #2 \"AIR Drone\" vesselLength=17.7m",
                GhostPlaybackLogic.FormatKscEndingLine(2, "AIR Drone", 17.7f, false));
            string water = GhostPlaybackLogic.FormatKscEndingLine(2, "Flea", 3.0f, true);
            Assert.StartsWith("Ending for ghost #2 \"Flea\" in the water: nothing drawn", water);
            Assert.DoesNotContain("Explosion for ghost", water);
        }

        [Fact]
        public void StockSplashMaxDimension_IgnoresZ_TheIlQuirk()
        {
            // PartBuoyancy.il:696-726 compares y twice, so z is never stored.
            Assert.Equal(2f, GhostPlaybackLogic.StockSplashMaxDimension(new Vector3(1f, 2f, 9f)));
            Assert.Equal(3f, GhostPlaybackLogic.StockSplashMaxDimension(new Vector3(3f, 1f, 9f)));
            Assert.Equal(1f, GhostPlaybackLogic.StockSplashMaxDimension(new Vector3(1f, 1f, 10f)));
        }

        [Fact]
        public void StockSplashStrength_IsTheUnclampedStockProduct()
        {
            Assert.Equal(10f * 0.1f * 2f, GhostPlaybackLogic.StockSplashStrength(10f, 2f));
            // FXMonger receives 7.5, not 1: the clamp is FXMonger's.
            Assert.Equal(30f * 0.1f * 2.5f, GhostPlaybackLogic.StockSplashStrength(30f, 2.5f));
            Assert.True(GhostPlaybackLogic.StockSplashStrength(30f, 2.5f) > 1f);
            Assert.True(GhostPlaybackLogic.StockSplashStrength(-5f, 2f) < 0f);
            Assert.Equal(0f, GhostPlaybackLogic.StockSplashStrength(float.NaN, 2f));
        }

        [Fact]
        public void SpeedAndCameraGates_AreExclusive()
        {
            Assert.False(GhostPlaybackLogic.PassesStockSplashSpeedGate(2.0));
            Assert.True(GhostPlaybackLogic.PassesStockSplashSpeedGate(2.0001));
            Assert.False(GhostPlaybackLogic.PassesStockSplashSpeedGate(double.NaN));
            Assert.True(GhostPlaybackLogic.PassesSplashCameraGate(4999.9f));
            Assert.False(GhostPlaybackLogic.PassesSplashCameraGate(5000f));
            Assert.False(GhostPlaybackLogic.PassesSplashCameraGate(float.NaN));
        }

        [Fact]
        public void SplashEndMargin_FloorAndLead()
        {
            Assert.Equal(1.0, GhostPlaybackLogic.SplashEndMargin(0.0));
            Assert.Equal(1.0, GhostPlaybackLogic.SplashEndMargin(5.0));
            Assert.Equal(2.0, GhostPlaybackLogic.SplashEndMargin(20.0), 9);
            Assert.Equal(1.0, GhostPlaybackLogic.SplashEndMargin(-30.0));
            Assert.Equal(1.0, GhostPlaybackLogic.SplashEndMargin(double.NaN));
        }

        [Fact]
        public void ResolveSplashPrefabIndex_MirrorsFxMongerSplash()
        {
            Assert.Equal(0, GhostPlaybackLogic.ResolveSplashPrefabIndex(0f, 5));
            Assert.Equal(2, GhostPlaybackLogic.ResolveSplashPrefabIndex(0.5f, 5));
            Assert.Equal(3, GhostPlaybackLogic.ResolveSplashPrefabIndex(0.99f, 5));
            Assert.Equal(4, GhostPlaybackLogic.ResolveSplashPrefabIndex(1f, 5));
            Assert.Equal(4, GhostPlaybackLogic.ResolveSplashPrefabIndex(7.5f, 5));
            Assert.Equal(0, GhostPlaybackLogic.ResolveSplashPrefabIndex(-1f, 5));
            Assert.Equal(0, GhostPlaybackLogic.ResolveSplashPrefabIndex(float.NaN, 5));
            Assert.Equal(-1, GhostPlaybackLogic.ResolveSplashPrefabIndex(0.5f, 0));
        }

        [Fact]
        public void ResolveSplashMotion_SurfaceVelocityThenAltitudeStep()
        {
            Vector3 down = new Vector3(0f, -1f, 0f);
            GhostSplashMotion m = GhostPlaybackLogic.ResolveSplashMotion(
                GhostSurfaceVelocitySource.Positions, new Vector3(30f, -40f, 0f), Vector3.zero, down,
                10.0, 5.0, 100.0, 100.1);
            Assert.Equal(50.0, (double)m.speed, 4);
            Assert.Equal(40.0, (double)m.descent, 4);
            Assert.Equal(GhostSplashSpeedSource.Positions, m.source);

            // No surface velocity: the descent from the altitude step, the speed from the recorded vector.
            m = GhostPlaybackLogic.ResolveSplashMotion(
                GhostSurfaceVelocitySource.None, Vector3.zero, new Vector3(0f, 0f, 12f), down,
                10.0, 9.0, 100.0, 100.5);
            Assert.Equal(12.0, (double)m.speed, 4);
            Assert.Equal(2.0, (double)m.descent, 4);
            Assert.Equal(GhostSplashSpeedSource.AltitudeStep, m.source);
            Assert.Equal("altitude-step", GhostPlaybackLogic.SplashSpeedSourceToken(m.source));

            // No step to read: NaN descent.
            m = GhostPlaybackLogic.ResolveSplashMotion(
                GhostSurfaceVelocitySource.None, Vector3.zero, Vector3.zero, down, double.NaN, 9.0, double.NaN, 100.5);
            Assert.True(float.IsNaN(m.descent));
            Assert.Equal(GhostSplashSpeedSource.None, m.source);

            m = GhostPlaybackLogic.ResolveSplashMotion(
                GhostSurfaceVelocitySource.SurfaceHold, Vector3.zero, Vector3.zero, down, 0, 0, 0, 1);
            Assert.Equal("hold", GhostPlaybackLogic.SplashSpeedSourceToken(m.source));
        }

        [Fact]
        public void ChooseSplashDragCube_DefaultElseOnlyElseFirst()
        {
            Assert.Equal(1, GhostPlaybackLogic.ChooseSplashDragCube(new[] { "PACKED", "Default" }));
            Assert.Equal(0, GhostPlaybackLogic.ChooseSplashDragCube(new[] { "A" }));
            Assert.Equal(0, GhostPlaybackLogic.ChooseSplashDragCube(new[] { "RETRACTED", "EXTENDED" }));
            Assert.Equal(-1, GhostPlaybackLogic.ChooseSplashDragCube(new string[0]));
            Assert.Equal(-1, GhostPlaybackLogic.ChooseSplashDragCube(null));
        }

        [Fact]
        public void ResolveSplashPartBox_LookupFoundOrStockDefault_TestLookupsNotCached()
        {
            int before = GhostPlaybackLogic.SplashBoxCacheCountForTesting;
            var found = GhostPlaybackLogic.ResolveSplashPartBox("mk1pod.v2", _ => new GhostPlaybackLogic.GhostSplashBox
            {
                center = new Vector3(0f, 0.2f, 0f),
                size = new Vector3(1.3f, 1.1f, 1.3f),
                found = true,
            });
            Assert.True(found.found);
            Assert.Equal(1.1f, found.size.y);

            var missing = GhostPlaybackLogic.ResolveSplashPartBox("fairing", _ => null);
            Assert.False(missing.found);
            Assert.Equal(new Vector3(1f, 1f, 1f), missing.size);

            var zero = GhostPlaybackLogic.ResolveSplashPartBox("odd", _ => new GhostPlaybackLogic.GhostSplashBox
            {
                size = Vector3.zero,
                found = true,
            });
            Assert.False(zero.found);
            Assert.Equal(before, GhostPlaybackLogic.SplashBoxCacheCountForTesting);
        }

        [Fact]
        public void IsSplashKerbalPartName_EvaKerbalsOnly()
        {
            Assert.True(GhostPlaybackLogic.IsSplashKerbalPartName("kerbalEVA"));
            Assert.True(GhostPlaybackLogic.IsSplashKerbalPartName("kerbalEVAfemaleFuture"));
            Assert.False(GhostPlaybackLogic.IsSplashKerbalPartName("mk1pod.v2"));
            Assert.False(GhostPlaybackLogic.IsSplashKerbalPartName(null));
        }

        [Fact]
        public void ComputeGhostSplashExtent_LargestOffsetPlusHalfDiagonal()
        {
            double e = GhostPlaybackLogic.ComputeGhostSplashExtent(
                new[] { Vector3.zero, new Vector3(0f, 3f, 0f) },
                new[] { new Vector3(2f, 0f, 0f), new Vector3(0f, 0f, 4f) });
            Assert.Equal(5.0, e, 5);
        }

        [Fact]
        public void IsPartDestroyedInWater_AtOrBelowTheMarginOverSeaOnAnOceanBody()
        {
            Assert.True(GhostPlaybackLogic.IsPartDestroyedInWater(true, -0.5, 1.0, true));
            Assert.True(GhostPlaybackLogic.IsPartDestroyedInWater(true, 1.0, 1.0, true));
            Assert.False(GhostPlaybackLogic.IsPartDestroyedInWater(true, 1.01, 1.0, true));
            // Below the datum on land (no sea under it), or a body with no ocean: it explodes.
            Assert.False(GhostPlaybackLogic.IsPartDestroyedInWater(true, -3.0, 1.0, false));
            Assert.False(GhostPlaybackLogic.IsPartDestroyedInWater(false, -3.0, 1.0, true));
            Assert.False(GhostPlaybackLogic.IsPartDestroyedInWater(true, double.NaN, 1.0, true));
            Assert.True(GhostPlaybackLogic.IsPartDestroyedInWater(true, 0.0, double.NaN, true));
        }

        [Fact]
        public void CollectVesselEndBlastParts_PartsInTheWaterPlayNoBlast()
        {
            var snap = new ConfigNode("VESSEL");
            foreach (var (name, pid) in new[] { ("probe", 11u), ("tank", 22u), ("engine", 33u) })
            {
                ConfigNode part = snap.AddNode("PART");
                part.AddValue("name", name);
                part.AddValue("persistentId", pid.ToString(CultureInfo.InvariantCulture));
            }
            var pids = new List<uint>();
            var positions = new List<Vector3d>();
            var powers = new List<double>();
            var inWater = new List<uint>();
            GhostPlaybackLogic.CollectVesselEndBlastParts(snap, new HashSet<uint> { 11, 22, 33 },
                pid => new Vector3d(pid, 0, 0), _ => 0.5f, 0.0, pids, positions, powers,
                new HashSet<uint> { 22, 33 }, inWater);
            Assert.Equal(new uint[] { 11 }, pids);
            Assert.Equal(new uint[] { 22, 33 }, inWater);

            // Without the set (the Space Center, the part parity rig) every part explodes as before.
            pids.Clear(); positions.Clear(); powers.Clear();
            GhostPlaybackLogic.CollectVesselEndBlastParts(snap, new HashSet<uint> { 11, 22, 33 },
                pid => new Vector3d(pid, 0, 0), _ => 0.5f, 0.0, pids, positions, powers);
            Assert.Equal(new uint[] { 11, 22, 33 }, pids);
        }

        [Fact]
        public void SkipExplosionForWaterDeath_OnlyForAPartJudgedInTheWater_WithItsLine()
        {
            var state = new GhostPlaybackState { vesselName = "Flea", splashWaterDeathPids = new HashSet<uint> { 100000u } };
            var inWater = new PartEvent { ut = 10.0, eventType = PartEventType.Destroyed, partPersistentId = 100000u, partName = "fuelTank" };
            var dry = new PartEvent { ut = 10.0, eventType = PartEventType.Destroyed, partPersistentId = 101111u, partName = "probe" };
            Assert.True(GhostPlaybackLogic.SkipExplosionForWaterDeath(state, inWater));
            Assert.False(GhostPlaybackLogic.SkipExplosionForWaterDeath(state, dry));
            Assert.False(GhostPlaybackLogic.SkipExplosionForWaterDeath(new GhostPlaybackState(), inWater));
            Assert.Single(logLines, l => l.Contains("[SplashFx]")
                && l.Contains("Ghost explosion suppressed: destroyed part of \"Flea\" pid=100000 part='fuelTank'")
                && l.Contains("reason=destroyed-in-water"));
        }

        #endregion

        #region Evaluation over a fake world

        private sealed class FakeWorld : IGhostSplashWorld
        {
            internal readonly Dictionary<uint, double> deepest = new Dictionary<uint, double>();
            internal readonly HashSet<uint> hidden = new HashSet<uint>();
            internal float cameraDistance = 100f;
            internal bool sea = true;
            internal bool live = true;
            internal string throwMessage;
            internal readonly List<float> splashedHowHard = new List<float>();

            public bool TryReadPart(GhostSplashPart part, out Vector3 boxCentreWorld, out Vector3 originWorld, out double deepestAltitude)
            {
                boxCentreWorld = new Vector3(part.pid, 0f, 0f);
                originWorld = boxCentreWorld;
                deepestAltitude = double.NaN;
                if (hidden.Contains(part.pid)) return false;
                deepestAltitude = deepest.TryGetValue(part.pid, out double d) ? d : 100.0;
                return true;
            }

            public float CameraDistance(Vector3 point) => cameraDistance;
            internal int seaReads;
            public bool IsSeaUnder(Vector3 point) { seaReads++; return sea; }

            public bool TrySplash(Vector3 point, float howHard, out bool unavailable, out string failure)
            {
                return GhostVisualBuilder.TryTriggerStockSplashFx(point, howHard, out unavailable, out failure,
                    isFxMongerAvailable: () => live,
                    splash: (p, h) =>
                    {
                        if (throwMessage != null) throw new InvalidOperationException(throwMessage);
                        splashedHowHard.Add(h);
                    });
            }
        }

        private static GhostSplashInfo MakeInfo(int partCount, float maxDim = 2.5f)
        {
            var info = new GhostSplashInfo { extent = 3.0 };
            info.parts = new GhostSplashPart[partCount];
            for (int i = 0; i < partCount; i++)
                info.parts[i] = new GhostSplashPart
                {
                    pid = (uint)(100000 + i * 1111),
                    partName = "part" + i,
                    maxDimension = maxDim,
                    fromDragCube = true,
                };
            return info;
        }

        private static GhostSplashMotion Fast(float descent = 30f, float speed = 40f)
            => new GhostSplashMotion { speed = speed, descent = descent, source = GhostSplashSpeedSource.Positions };

        private static int Evaluate(GhostSplashInfo info, FakeWorld world, GhostSplashFrameMode mode,
            ref int frameCount, List<GhostSplashFiring> fired, ref GhostSplashRefusals refused,
            GhostSplashMotion? motion = null, GhostSplashTrigger trigger = GhostSplashTrigger.Edge,
            bool onMainBody = true, IList<uint> dying = null, int cap = GhostPlayback.MaxGhostSplashesPerFrame)
        {
            return GhostPlaybackLogic.EvaluateGhostSplashParts(info, world, mode, trigger, motion ?? Fast(),
                onMainBody, dying, ref frameCount, cap, fired, ref refused);
        }

        [Fact]
        public void Evaluate_ReseedSetsWetAndFiresNothing_ThenOneSplashPerCrossing()
        {
            var info = MakeInfo(1);
            var world = new FakeWorld();
            uint pid = info.parts[0].pid;
            int frame = 0;
            var fired = new List<GhostSplashFiring>();
            var refused = new GhostSplashRefusals();

            // First evaluation: already under water, a ghost that appears afloat never splashes.
            world.deepest[pid] = -0.3;
            Assert.Equal(0, Evaluate(info, world, GhostSplashFrameMode.ReseedFirst, ref frame, fired, ref refused));
            Assert.True(info.parts[0].wet);
            Assert.Empty(world.splashedHowHard);

            // Rises clear: resets. Comes back: one splash. Stays wet: quiet.
            world.deepest[pid] = 5.0;
            Assert.Equal(0, Evaluate(info, world, GhostSplashFrameMode.Step, ref frame, fired, ref refused));
            Assert.False(info.parts[0].wet);
            world.deepest[pid] = -0.1;
            Assert.Equal(1, Evaluate(info, world, GhostSplashFrameMode.Step, ref frame, fired, ref refused));
            world.deepest[pid] = -0.4;
            Assert.Equal(0, Evaluate(info, world, GhostSplashFrameMode.Step, ref frame, fired, ref refused));
            Assert.Single(world.splashedHowHard);
            Assert.Equal(1, frame);

            // A backward step (a loop wrap) over a dry pose and a jump past a crossing: no splash.
            world.deepest[pid] = 5.0;
            Evaluate(info, world, GhostSplashFrameMode.ReseedBackward, ref frame, fired, ref refused);
            Assert.False(info.parts[0].wet);
            world.deepest[pid] = -2.0;
            Assert.Equal(0, Evaluate(info, world, GhostSplashFrameMode.ReseedJump, ref frame, fired, ref refused));
            Assert.True(info.parts[0].wet);
            Assert.Single(world.splashedHowHard);
        }

        [Fact]
        public void Evaluate_ABobbingFloatingPart_SplashesExactlyOnce()
        {
            // SPL-1 `2026-11-28_1642`: the afloat row's parts crossed 0 every few frames at the
            // waterline and re-fired. With the re-arm hysteresis only the first entry splashes.
            var info = MakeInfo(1, maxDim: 1.2f);
            var world = new FakeWorld();
            uint pid = info.parts[0].pid;
            int frame = 0;
            var fired = new List<GhostSplashFiring>();
            var refused = new GhostSplashRefusals();
            world.deepest[pid] = 3.0;
            Evaluate(info, world, GhostSplashFrameMode.ReseedFirst, ref frame, fired, ref refused);
            double[] bob = { 1.5, 0.6, 0.1, -0.06, 0.02, -0.03, 0.04, 0.00, -0.05, 0.3, -0.02, 0.45, 0.01, -0.04 };
            int total = 0;
            foreach (double d in bob)
            {
                world.deepest[pid] = d;
                total += Evaluate(info, world, GhostSplashFrameMode.Step, ref frame, fired, ref refused, Fast(3f, 4f));
            }
            Assert.Equal(1, total);
            Assert.Single(world.splashedHowHard);

            // A ghost that appears already at the waterline (a reseed, the afloat row) never splashes.
            var afloat = MakeInfo(1, maxDim: 1.2f);
            var w2 = new FakeWorld();
            w2.deepest[afloat.parts[0].pid] = 0.03;
            Evaluate(afloat, w2, GhostSplashFrameMode.ReseedFirst, ref frame, fired, ref refused);
            foreach (double d in bob)
            {
                w2.deepest[afloat.parts[0].pid] = Math.Min(d, 0.4);
                Evaluate(afloat, w2, GhostSplashFrameMode.Step, ref frame, fired, ref refused, Fast(3f, 4f));
            }
            Assert.Empty(w2.splashedHowHard);
        }

        [Fact]
        public void JudgeWaterDeaths_DepthFirstThenTheSea()
        {
            var info = MakeInfo(3);
            var world = new FakeWorld();
            world.deepest[info.parts[0].pid] = -0.4;   // in the water
            world.deepest[info.parts[1].pid] = 0.8;    // within the 1 m end margin
            world.deepest[info.parts[2].pid] = 30.0;   // well above: no terrain query
            var into = new HashSet<uint>();
            Assert.Equal(0, GhostPlaybackLogic.JudgeWaterDeaths(world, info, new List<uint>(), false, 1.0, into));
            Assert.Equal(2, GhostPlaybackLogic.JudgeWaterDeaths(world, info, null, true, 1.0, into));
            Assert.Equal(2, world.seaReads);
            Assert.Contains(info.parts[0].pid, into);
            Assert.Contains(info.parts[1].pid, into);
            Assert.DoesNotContain(info.parts[2].pid, into);

            // Only the listed dying parts outside a Destroyed ending; over land none.
            into.Clear();
            Assert.Equal(1, GhostPlaybackLogic.JudgeWaterDeaths(world, info, new List<uint> { info.parts[0].pid }, false, 1.0, into));
            world.sea = false;
            into.Clear();
            Assert.Equal(0, GhostPlaybackLogic.JudgeWaterDeaths(world, info, null, true, 1.0, into));
        }

        [Fact]
        public void ADestroyedEndingBelowTheSea_SplashesAndSuppressesTheBlasts()
        {
            // The overlap copy expiry path (and every end path): the end evaluation judges the parts
            // in the water, fires their splash under the gates, and the end blasts skip them.
            var info = MakeInfo(2);
            var world = new FakeWorld();
            uint p0 = info.parts[0].pid, p1 = info.parts[1].pid;
            int frame = 0;
            var fired = new List<GhostSplashFiring>();
            var refused = new GhostSplashRefusals();
            world.deepest[p0] = 4.0;
            world.deepest[p1] = 4.0;
            Evaluate(info, world, GhostSplashFrameMode.ReseedFirst, ref frame, fired, ref refused);
            world.deepest[p0] = -0.2;
            world.deepest[p1] = -0.5;
            var inWaterSet = new HashSet<uint>();
            GhostPlaybackLogic.JudgeWaterDeaths(world, info, null, true, GhostPlaybackLogic.SplashEndMargin(20.0), inWaterSet);
            Assert.Equal(2, Evaluate(info, world, GhostSplashFrameMode.Step, ref frame, fired, ref refused, Fast(20f),
                trigger: GhostSplashTrigger.End));

            var snap = new ConfigNode("VESSEL");
            foreach (uint pid in new[] { p0, p1 })
            {
                ConfigNode part = snap.AddNode("PART");
                part.AddValue("name", "tank");
                part.AddValue("persistentId", pid.ToString(CultureInfo.InvariantCulture));
            }
            var pids = new List<uint>();
            var inWater = new List<uint>();
            GhostPlaybackLogic.CollectVesselEndBlastParts(snap, new HashSet<uint> { p0, p1 },
                pid => new Vector3d(pid, 0, 0), _ => 0.5f, 0.0, pids, new List<Vector3d>(), new List<double>(),
                inWaterSet, inWater);
            Assert.Empty(pids);
            Assert.Equal(2, inWater.Count);
        }

        [Fact]
        public void ShouldEvaluateLoopPauseEndSplash_FirstPauseFrameOnly()
        {
            Assert.True(GhostPlaybackLogic.ShouldEvaluateLoopPauseEndSplash(false, false, false));
            Assert.False(GhostPlaybackLogic.ShouldEvaluateLoopPauseEndSplash(true, false, false));
            Assert.False(GhostPlaybackLogic.ShouldEvaluateLoopPauseEndSplash(false, true, false));
            Assert.False(GhostPlaybackLogic.ShouldEvaluateLoopPauseEndSplash(false, false, true));
        }

        [Fact]
        public void SplashBodyNameAtUT_ThePointAtOrBefore()
        {
            var pts = new List<TrajectoryPoint>
            {
                new TrajectoryPoint { ut = 10, bodyName = "Kerbin" },
                new TrajectoryPoint { ut = 20, bodyName = "Mun" },
            };
            Assert.Equal("Kerbin", GhostPlaybackLogic.SplashBodyNameAtUT(pts, 5));
            Assert.Equal("Kerbin", GhostPlaybackLogic.SplashBodyNameAtUT(pts, 15));
            Assert.Equal("Mun", GhostPlaybackLogic.SplashBodyNameAtUT(pts, double.MaxValue));
            Assert.Null(GhostPlaybackLogic.SplashBodyNameAtUT(new List<TrajectoryPoint>(), 5));
        }

        [Fact]
        public void Evaluate_HandsFxMongerTheUnclampedStrength_AndRecordsIt()
        {
            GhostTransientFxRecord.Arm();
            var info = MakeInfo(1, maxDim: 2.5f);
            var world = new FakeWorld();
            world.deepest[info.parts[0].pid] = 5.0;
            int frame = 0;
            var fired = new List<GhostSplashFiring>();
            var refused = new GhostSplashRefusals();
            Evaluate(info, world, GhostSplashFrameMode.ReseedFirst, ref frame, fired, ref refused);
            world.deepest[info.parts[0].pid] = -0.2;
            Assert.Equal(1, Evaluate(info, world, GhostSplashFrameMode.Step, ref frame, fired, ref refused, Fast(30f)));
            Assert.Equal(30f * 0.1f * 2.5f, world.splashedHowHard[0]);
            Assert.Equal(30f * 0.1f * 2.5f, fired[0].howHard);
            var e = GhostTransientFxRecord.Entries.Single();
            Assert.Equal(GhostTransientFxKind.StockSplash, e.Kind);
            Assert.Equal((double)(30f * 0.1f * 2.5f), e.Power, 6);
        }

        [Fact]
        public void Evaluate_RefusedCandidatesStayWet_NoLateSplash()
        {
            var info = MakeInfo(1);
            var world = new FakeWorld();
            uint pid = info.parts[0].pid;
            int frame = 0;
            var fired = new List<GhostSplashFiring>();
            var refused = new GhostSplashRefusals();
            Evaluate(info, world, GhostSplashFrameMode.ReseedFirst, ref frame, fired, ref refused);

            world.deepest[pid] = -0.1;
            Assert.Equal(0, Evaluate(info, world, GhostSplashFrameMode.Step, ref frame, fired, ref refused, Fast(1f, 1.5f)));
            Assert.Equal(1, refused.slow);
            Assert.True(info.parts[0].wet);
            // Faster on the next frame, still wet: the crossing already had its answer.
            Assert.Equal(0, Evaluate(info, world, GhostSplashFrameMode.Step, ref frame, fired, ref refused));
            Assert.Equal("slow", GhostPlaybackLogic.SplashRefusalLeadReason(refused));
        }

        [Fact]
        public void Evaluate_GateOrder_MainBodyCameraSea()
        {
            int frame = 0;
            var fired = new List<GhostSplashFiring>();

            GhostSplashRefusals Run(Action<FakeWorld> setup, bool mainBody)
            {
                var info = MakeInfo(1);
                var world = new FakeWorld();
                setup(world);
                var r = new GhostSplashRefusals();
                Evaluate(info, world, GhostSplashFrameMode.ReseedFirst, ref frame, fired, ref r);
                world.deepest[info.parts[0].pid] = -0.1;
                Evaluate(info, world, GhostSplashFrameMode.Step, ref frame, fired, ref r, onMainBody: mainBody);
                Assert.Empty(world.splashedHowHard);
                Assert.True(info.parts[0].wet);
                return r;
            }

            Assert.Equal(1, Run(w => { }, mainBody: false).notMainBody);
            Assert.Equal(1, Run(w => w.cameraDistance = 5000f, mainBody: true).cameraFar);
            Assert.Equal(1, Run(w => w.sea = false, mainBody: true).notSea);
            Assert.Equal(1, Run(w => w.live = false, mainBody: true).noFxMonger);
            var failed = Run(w => w.throwMessage = "boom", mainBody: true);
            Assert.Equal(1, failed.callFailed);
            Assert.Equal("boom", failed.lastFailure);
            Assert.Equal("stock-call-failed", GhostPlaybackLogic.SplashRefusalLeadReason(failed));
            Assert.Equal(0, frame);
        }

        [Fact]
        public void Evaluate_FrameCapAcrossGhosts()
        {
            int frame = 0;
            var fired = new List<GhostSplashFiring>();
            var refused = new GhostSplashRefusals();
            var a = MakeInfo(6);
            var b = MakeInfo(6);
            var wa = new FakeWorld();
            var wb = new FakeWorld();
            Evaluate(a, wa, GhostSplashFrameMode.ReseedFirst, ref frame, fired, ref refused);
            Evaluate(b, wb, GhostSplashFrameMode.ReseedFirst, ref frame, fired, ref refused);
            foreach (var p in a.parts) wa.deepest[p.pid] = -0.1;
            foreach (var p in b.parts) wb.deepest[p.pid] = -0.1;

            Assert.Equal(6, Evaluate(a, wa, GhostSplashFrameMode.Step, ref frame, fired, ref refused));
            Assert.Equal(2, Evaluate(b, wb, GhostSplashFrameMode.Step, ref frame, fired, ref refused));
            Assert.Equal(GhostPlayback.MaxGhostSplashesPerFrame, frame);
            Assert.Equal(4, refused.frameCap);
            Assert.All(b.parts, p => Assert.True(p.wet));
        }

        [Fact]
        public void Evaluate_EndMarginAndDyingParts()
        {
            int frame = 0;
            var fired = new List<GhostSplashFiring>();
            var refused = new GhostSplashRefusals();
            var info = MakeInfo(2);
            var world = new FakeWorld();
            uint p0 = info.parts[0].pid, p1 = info.parts[1].pid;
            Evaluate(info, world, GhostSplashFrameMode.ReseedFirst, ref frame, fired, ref refused);

            // 0.6 m above the datum: dry on a normal frame...
            world.deepest[p0] = 0.6;
            world.deepest[p1] = 0.6;
            Assert.Equal(0, Evaluate(info, world, GhostSplashFrameMode.Step, ref frame, fired, ref refused, Fast(5f)));
            // ...but a part whose Destroyed event applies this frame takes the end margin.
            Assert.Equal(1, Evaluate(info, world, GhostSplashFrameMode.Step, ref frame, fired, ref refused, Fast(5f),
                dying: new List<uint> { p1 }));
            Assert.Equal(p1, fired.Last().pid);
            // The end trigger takes it for every part not yet wet.
            Assert.Equal(1, Evaluate(info, world, GhostSplashFrameMode.Step, ref frame, fired, ref refused, Fast(5f),
                trigger: GhostSplashTrigger.End));
            Assert.Equal(p0, fired.Last().pid);
        }

        [Fact]
        public void Evaluate_HiddenPartsSkippedHoldAndAllDry()
        {
            int frame = 0;
            var fired = new List<GhostSplashFiring>();
            var refused = new GhostSplashRefusals();
            var info = MakeInfo(1);
            var world = new FakeWorld();
            uint pid = info.parts[0].pid;
            world.deepest[pid] = -1;
            Evaluate(info, world, GhostSplashFrameMode.ReseedFirst, ref frame, fired, ref refused);
            Assert.True(info.parts[0].wet);

            // The ghost rose above the band: all dry by the flag.
            GhostPlaybackLogic.MarkGhostSplashAllDry(info);
            Assert.True(info.allDry);
            Assert.False(info.parts[0].wet);

            // A hidden (destroyed, decoupled) part is skipped and keeps its flag.
            world.hidden.Add(pid);
            Assert.Equal(0, Evaluate(info, world, GhostSplashFrameMode.Step, ref frame, fired, ref refused));
            Assert.False(info.allDry);
            Assert.False(info.parts[0].wet);

            // Hold evaluates nothing.
            world.hidden.Clear();
            Assert.Equal(0, Evaluate(info, world, GhostSplashFrameMode.Hold, ref frame, fired, ref refused));
            Assert.False(info.parts[0].wet);
            Assert.Equal(1, Evaluate(info, world, GhostSplashFrameMode.Step, ref frame, fired, ref refused));
        }

        [Fact]
        public void CollectDestroyedPartsDueThisFrame_FromCursorUpToUt()
        {
            var traj = new MockTrajectory();
            traj.PartEvents.Add(new PartEvent { ut = 10, partPersistentId = 1, eventType = PartEventType.Destroyed });
            traj.PartEvents.Add(new PartEvent { ut = 11, partPersistentId = 2, eventType = PartEventType.Decoupled });
            traj.PartEvents.Add(new PartEvent { ut = 12, partPersistentId = 3, eventType = PartEventType.Destroyed });
            traj.PartEvents.Add(new PartEvent { ut = 12, partPersistentId = 3, eventType = PartEventType.Destroyed });
            traj.PartEvents.Add(new PartEvent { ut = 13, partPersistentId = 4, eventType = PartEventType.Destroyed });
            var state = new GhostPlaybackState { partEventIndex = 1 };
            var pids = new List<uint>();
            GhostPlaybackEngine.CollectDestroyedPartsDueThisFrame(traj, state, 12.0, pids);
            Assert.Equal(new uint[] { 3 }, pids);
        }

        [Fact]
        public void GhostPlaybackState_ClearLoadedVisualReferences_DropsTheSplashCache()
        {
            var state = new GhostPlaybackState { splashInfo = MakeInfo(1) };
            state.ClearLoadedVisualReferences();
            Assert.Null(state.splashInfo);
        }

        #endregion

        #region Stock call seam

        [Fact]
        public void TryTriggerStockSplashFx_UnavailableThrowsAndPassesHowHardUnclamped()
        {
            bool called = false;
            Assert.False(GhostVisualBuilder.TryTriggerStockSplashFx(Vector3.zero, 0.5f, out bool unavailable,
                out string why, isFxMongerAvailable: () => false, splash: (p, h) => called = true));
            Assert.True(unavailable);
            Assert.False(called);
            Assert.Equal(GhostVisualBuilder.NoLiveFxMongerReason, why);

            Assert.False(GhostVisualBuilder.TryTriggerStockSplashFx(Vector3.zero, 0.5f, out unavailable, out why,
                isFxMongerAvailable: () => true, splash: (p, h) => throw new InvalidOperationException("nope")));
            Assert.False(unavailable);
            Assert.Equal("nope", why);

            float got = -1f;
            Vector3 at = Vector3.zero;
            Assert.True(GhostVisualBuilder.TryTriggerStockSplashFx(new Vector3(1f, 2f, 3f), 7.5f, out unavailable, out why,
                isFxMongerAvailable: () => true, splash: (p, h) => { got = h; at = p; }));
            Assert.Equal(7.5f, got);
            Assert.Equal(new Vector3(1f, 2f, 3f), at);
            Assert.Null(why);
        }

        #endregion

        #region Log lines

        [Fact]
        public void FormatGhostSplashLine_InvariantUnderGermanCulture()
        {
            CultureInfo saved = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");
                var fired = new List<GhostSplashFiring>
                {
                    new GhostSplashFiring
                    {
                        pid = 601857151, partName = "MallardHull", speed = 41.27f, descent = 3.5f,
                        maxDimension = 2.75f, fromDragCube = true, howHard = 0.9637f, cameraDistance = 88.4f,
                        deepestAltitude = -0.1234, position = new Vector3(1.5f, -2.27f, 3f),
                    },
                };
                string line = GhostPlaybackLogic.FormatGhostSplashLine(
                    3, "Mallard", 0, 803.144, GhostSplashTrigger.End, fired, 1, GhostSplashSpeedSource.Positions, 5);
                Assert.StartsWith("Ghost splash: ghost #3 \"Mallard\" cycle=0 ut=803.14 trigger=end fired=1 skipped=1 " +
                                  "speedSource=positions route=fxmonger [pid=601857151 part='MallardHull' " +
                                  "speed=41.3 descent=3.5 maxDim=2.75 dimSource=dragcube howHard=0.964 prefabIndex=3/5 " +
                                  "camDist=88 deepest=-0.12 pos=(1.5,-2.3,3.0)]", line);
                Assert.DoesNotContain("destroyed-in-water", line);

                // A part that died in the water: its splash carries the reason (owner ruling Q1 b).
                string dying = GhostPlaybackLogic.FormatGhostSplashLine(
                    3, "Mallard", 0, 803.144, GhostSplashTrigger.PartDestroyed, fired, 0,
                    GhostSplashSpeedSource.Positions, 5, new HashSet<uint> { 601857151 });
                Assert.Contains("trigger=part-destroyed", dying);
                Assert.EndsWith("pos=(1.5,-2.3,3.0) reason=destroyed-in-water]", dying);

                Assert.Equal("Ghost explosion suppressed: destroyed part of \"Mallard\" pid=7 part='fuelTank' " +
                             "deepest=-0.40 reason=destroyed-in-water (stock shows only the splash, owner ruling Q1 2026-11-28)",
                    GhostPlaybackLogic.FormatWaterDeathExplosionSuppressedLine(
                        "destroyed part of \"Mallard\"", 7, "fuelTank", -0.4));
                Assert.DoesNotContain("Ghost splash: ", GhostPlaybackLogic.FormatWaterDeathExplosionSuppressedLine(
                    "x", 7, null, double.NaN));
                Assert.Equal("Ghost explosion suppressed: end of ghost #2 \"Flea\" inWater=2 exploding=1 pids=[11,22] " +
                             "reason=destroyed-in-water (stock shows only the splash, owner ruling Q1 2026-11-28)",
                    GhostPlaybackLogic.FormatVesselEndWaterDeathLine("ghost #2 \"Flea\"", new List<uint> { 11, 22 }, 1));
                // The harness lane's regex.
                Assert.Matches("Ghost splash: ghost #[0-9]+ \"Mallard\" .*trigger=(edge|end) fired=[1-9]", line);
                Assert.Contains("route=fxmonger", line);

                string edge = GhostPlaybackLogic.FormatGhostSplashLine(
                    0, "X", 2, 1.0, GhostSplashTrigger.Edge, fired, 0, GhostSplashSpeedSource.AltitudeStep, 0);
                Assert.DoesNotContain("explosion=", edge);
                Assert.Contains("prefabIndex=-1/0", edge);

                string gate = GhostPlaybackLogic.FormatGhostSplashGateLine(3, "Mallard", "rails-warp", "ut=1223.50 trigger=edge");
                Assert.Equal("Ghost splash gate: ghost #3 \"Mallard\" reason=rails-warp ut=1223.50 trigger=edge", gate);
                Assert.DoesNotContain("Ghost splash: ", gate);

                var r = new GhostSplashRefusals { slow = 2, frameCap = 1, lastFailure = null };
                string detail = GhostPlaybackLogic.FormatGhostSplashRefusalDetail(r, 12.346, GhostSplashTrigger.Edge);
                Assert.Equal("ut=12.35 trigger=edge slow=2 camera-far=0 not-sea=0 not-main-body=0 frame-cap=1 " +
                             "no-fxmonger=0 stock-call-failed=0", detail);
                Assert.Equal("dt=0.750 ut=10.75 trigger=end",
                    GhostPlaybackLogic.FormatGhostSplashReseedDetail(10.0, 10.75, "end"));
                Assert.Equal("dt=none ut=10.75 trigger=edge",
                    GhostPlaybackLogic.FormatGhostSplashReseedDetail(double.NaN, 10.75, "edge"));

                var info = MakeInfo(3);
                info.dragCubeParts = 2;
                info.defaultParts = 1;
                info.extent = 4.5;
                Assert.Equal("Ghost splash info built for ghost #7 \"Mallard\": parts=3 kerbals=0 extent=4.50 dragcube=2 default=1",
                    GhostPlaybackLogic.FormatGhostSplashBuildLine(7, "Mallard", info));
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = saved;
            }
        }

        #endregion

        #region Source gates

        private static string RepoRoot()
        {
            string dir = AppDomain.CurrentDomain.BaseDirectory;
            for (int i = 0; i < 8 && dir != null; i++)
            {
                if (Directory.Exists(Path.Combine(dir, "Source", "Parsek")))
                    return dir;
                dir = Path.GetDirectoryName(dir.TrimEnd(Path.DirectorySeparatorChar));
            }
            throw new InvalidOperationException("repo root not found");
        }

        private static string ReadGhostSource(string file)
            => File.ReadAllText(Path.Combine(RepoRoot(), "Source", "Parsek", "Ghost", file));

        private static string StripLineComments(string src)
            => SourceScanText.StripCSharpComments(src);

        [Fact]
        public void SourceGate_SplashRunsBeforeThePartEventsInApplyFrameVisuals()
        {
            string src = StripLineComments(ReadGhostSource("GhostPlaybackEngine.InRangeRender.cs"));
            int method = src.IndexOf("private void ApplyFrameVisuals(", StringComparison.Ordinal);
            Assert.True(method >= 0);
            int splash = src.IndexOf("UpdateGhostSplash(", method, StringComparison.Ordinal);
            int parts = src.IndexOf("ApplyPartStateForFrame(", method, StringComparison.Ordinal);
            Assert.True(splash > method && parts > splash,
                "UpdateGhostSplash must run before ApplyPartStateForFrame in ApplyFrameVisuals");
        }

        [Fact]
        public void SourceGate_EndHooksSitBeforeTheirExplosionsAndEndEvents()
        {
            string completion = StripLineComments(ReadGhostSource("GhostPlaybackEngine.Completion.cs"));
            int handle = completion.IndexOf("private void HandlePastEndGhost(", StringComparison.Ordinal);
            int end = completion.IndexOf("EvaluateGhostSplashAtEnd(", handle, StringComparison.Ordinal);
            int boom = completion.IndexOf("TriggerExplosionIfDestroyed(", handle, StringComparison.Ordinal);
            Assert.True(handle >= 0 && end > handle && boom > end);

            string copyEnds = StripLineComments(ReadGhostSource("GhostPlaybackEngine.LoopCopyEnds.cs"));
            int apply = copyEnds.IndexOf("private void ApplyEndPartEvents(", StringComparison.Ordinal);
            int cEnd = copyEnds.IndexOf("EvaluateGhostSplashAtEnd(", apply, StringComparison.Ordinal);
            int cParts = copyEnds.IndexOf("ApplyPartStateForFrame(", apply, StringComparison.Ordinal);
            Assert.True(apply >= 0 && cEnd > apply && cParts > cEnd);
        }

        [Fact]
        public void SourceGate_SplashCallsFxMongerSplashAndReadsNoActiveVessel()
        {
            string engine = StripLineComments(ReadGhostSource("GhostPlaybackEngine.Splash.cs"));
            string logic = StripLineComments(ReadGhostSource("GhostPlaybackLogic.Splash.cs"));
            string fx = StripLineComments(ReadGhostSource("GhostVisualBuilder.TransientFx.cs"));
            Assert.DoesNotContain("ActiveVessel", engine);
            Assert.DoesNotContain("ActiveVessel", logic);
            Assert.Contains("FXMonger.Splash(", fx);
            Assert.Contains("GhostVisualBuilder.TryTriggerStockSplashFx(", engine);
        }

        [Fact]
        public void SourceGate_TheWaterDeathCheckGuardsBothExplosionPaths()
        {
            string events = StripLineComments(ReadGhostSource("GhostPlaybackLogic.PartEvents.cs"));
            int destroyed = events.IndexOf("private static GhostPartEventOutcome ApplyDestroyedPartEvent(", StringComparison.Ordinal);
            int check = events.IndexOf("SkipExplosionForWaterDeath(state, evt)", destroyed, StringComparison.Ordinal);
            int boom = events.IndexOf("PlayPartDestroyedFxAtPart(", destroyed, StringComparison.Ordinal);
            Assert.True(destroyed >= 0 && check > destroyed && boom > check);

            string blasts = StripLineComments(ReadGhostSource("GhostPlaybackLogic.VesselEndBlasts.cs"));
            Assert.Contains("state.splashWaterDeathPids, inWater, carriedOnPids);", blasts);

            string completion = StripLineComments(ReadGhostSource("GhostPlaybackEngine.Completion.cs"));
            int early = completion.IndexOf("private bool TryHandleEarlyDestroyedDebrisCompletion(", StringComparison.Ordinal);
            int eEnd = completion.IndexOf("EvaluateGhostSplashAtEnd(", early, StringComparison.Ordinal);
            int eBoom = completion.IndexOf("TriggerExplosionIfDestroyed(", early, StringComparison.Ordinal);
            Assert.True(early >= 0 && eEnd > early && eBoom > eEnd);

            // The standalone overlap copy expiry: the end evaluation on the path that has no own-end
            // part events, before the expiry explosion.
            string loop = StripLineComments(ReadGhostSource("GhostPlaybackEngine.LoopPlayback.cs"));
            int expiry = loop.IndexOf("bool overlapExpiryRetired = false;", StringComparison.Ordinal);
            int ownEnd = loop.IndexOf("if (ends.AtOwnEnd && !overlapExpiryRetired)", expiry, StringComparison.Ordinal);
            int other = loop.IndexOf("else if (!overlapExpiryRetired)", ownEnd, StringComparison.Ordinal);
            int otherEnd = loop.IndexOf("EvaluateGhostSplashAtEnd(index, traj, ovState, endUT", other, StringComparison.Ordinal);
            int expiryBoom = loop.IndexOf("TriggerExplosionIfDestroyed(ovState", other, StringComparison.Ordinal);
            Assert.True(expiry >= 0 && ownEnd > expiry && other > ownEnd && otherEnd > other && expiryBoom > otherEnd);
            Assert.Contains("ShouldEvaluateLoopPauseEndSplash(", loop);
        }

        [Fact]
        public void SourceGate_TheSpaceCenterJudgesWaterDeathsBeforeEveryExplosionPath()
        {
            string ksc = StripLineComments(File.ReadAllText(Path.Combine(RepoRoot(), "Source", "Parsek", "Controllers", "ParsekKSC.cs")));
            // Every part-event walk is preceded by the judge.
            int walks = Regex.Matches(ksc, @"GhostPlaybackLogic\.ApplyPartEvents\(").Count;
            int judged = Regex.Matches(ksc, @"JudgeKscWaterDeaths\([^;]*destroyedEnd: false\);\s*GhostPlaybackLogic\.ApplyPartEvents\(").Count;
            Assert.True(walks >= 4);
            Assert.Equal(walks, judged);
            // The Destroyed ending: judged before the per-part blasts, and no explosion sound when
            // only the water was left.
            int end = ksc.IndexOf("JudgeKscWaterDeaths(recIdx, rec, state, double.MaxValue, destroyedEnd: true);", StringComparison.Ordinal);
            int blasts = ksc.IndexOf("GhostPlaybackLogic.TryPlayVesselEndBlasts(state,", StringComparison.Ordinal);
            Assert.True(end >= 0 && blasts > end);
            Assert.Contains("if (!onlyWater && ShouldQueueKscExplicitExplosionAudio(", ksc);
            string splash = StripLineComments(File.ReadAllText(Path.Combine(RepoRoot(), "Source", "Parsek", "Controllers", "ParsekKSC.Splash.cs")));
            Assert.Contains("GhostPlaybackLogic.JudgeWaterDeaths(this,", splash);
            // The Space Center's end margin follows the recorded descent, never the bare 1 m floor.
            Assert.DoesNotContain("SplashEndMargin(double.NaN)", splash);
            Assert.Contains("GhostPlaybackLogic.SplashEndMargin(descent)", splash);
            Assert.Contains("EstimateSplashDescentFromPoints(rec.Points, rec.TrackSections, ut)", splash);
            Assert.DoesNotContain("TryTriggerStockSplashFx", splash);
        }

        #endregion

        #region Helpers

        private static double[] RandomUnit(System.Random rng)
        {
            double x, y, z, n;
            do
            {
                x = rng.NextDouble() * 2 - 1;
                y = rng.NextDouble() * 2 - 1;
                z = rng.NextDouble() * 2 - 1;
                n = Math.Sqrt(x * x + y * y + z * z);
            } while (n < 1e-3 || n > 1);
            return new[] { x / n, y / n, z / n };
        }

        // A random rotation matrix (Rodrigues), columns the rotated part axes.
        private static double[,] RandomRotation(System.Random rng)
        {
            double[] k = RandomUnit(rng);
            double a = rng.NextDouble() * Math.PI * 2;
            double c = Math.Cos(a), s = Math.Sin(a), t = 1 - c;
            return new double[,]
            {
                { t * k[0] * k[0] + c, t * k[0] * k[1] - s * k[2], t * k[0] * k[2] + s * k[1] },
                { t * k[0] * k[1] + s * k[2], t * k[1] * k[1] + c, t * k[1] * k[2] - s * k[0] },
                { t * k[0] * k[2] - s * k[1], t * k[1] * k[2] + s * k[0], t * k[2] * k[2] + c },
            };
        }

        #endregion
    }
}
