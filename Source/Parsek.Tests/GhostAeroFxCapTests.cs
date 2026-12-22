using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The reentry fire cap (owner ruling 2026-11-28 18:15, "Nearest 4, faint glow beyond"; todo
    /// GHOST-REENTRY-FIRE-PERF; design-part-ghost-parity.md G.7 "Y1 cap as built"): the nearest
    /// selection with hysteresis, the glow gate and the glow's tint and size.
    /// </summary>
    public class GhostAeroFxCapTests
    {
        // --- constants ---

        [Fact]
        public void TheCapIsFourAndTheGlowIsFaint()
        {
            Assert.Equal(4, GhostAeroFx.FullFireCap);
            Assert.InRange(GhostAeroFx.GlowBrightness, 0.01f, 0.5f);
            Assert.True(GhostAeroFx.FullFireHysteresisFraction > 0f);
            Assert.True(GhostAeroFx.FullFireHysteresisMinMeters > 0f);
            // TransparentFX: not one of the layers stock's FX camera draws (0 and 17).
            Assert.False(GhostAeroFx.LayerSeenByStockFx(GhostAeroFx.GlowLayer, 0x20001, 1));
        }

        // --- the reach (owner words 2026-12-16; todo REENTRY-FIRE-300M-REACH) ---

        [Fact]
        public void TheReachIsTheNearGhostRange()
            => Assert.Equal((float)DistanceThresholds.GhostFlight.NearGhostRangeMeters, GhostAeroFx.FullFireReachMeters);

        // catches: the watched ship's stage losing its fire 1.6 s after separation (played log
        // 2026-12-16 18:39:36.891, ghost #303 at 303 m, fx 0.586, at 1x).
        [Theory]
        [InlineData(303f, true)]
        [InlineData(-10f, true)]
        [InlineData(100f, false)]
        public void ASeparatedStage_KeepsItsFullFireOutToTheReach(float distance, bool draws)
        {
            // The other two are counted from the shipped reach, so the one constant can move.
            if (distance != 303f) distance += GhostAeroFx.FullFireReachMeters;
            float reach = GhostAeroFx.GhostReach(GhostAeroFx.StockReach(60f), GhostAeroFx.FullFireReachMeters);
            GhostAeroSheathDecision d = GhostAeroFx.DecideSheath(0.586f, false, false, 3, true,
                GhostAeroFx.WithinReach(distance, 5f, GhostAeroFx.ReachFor(reach, false)), 94, false);
            Assert.Equal(draws ? GhostAeroSheathDecision.Draw : GhostAeroSheathDecision.OutOfReach, d);
            Assert.Equal(!draws, GhostAeroFx.DecideGlow(d, 94, false));
        }

        [Theory]
        [InlineData(300f, 2300f, 2300f)]
        [InlineData(2986f, 2300f, 2986f)]    // zoomed far out: stock's own rule still wins
        [InlineData(300f, 300f, 300f)]       // the measurement lane's 300 m pose
        [InlineData(300f, float.NaN, 300f)]
        public void GhostReach_IsTheFartherOfTheTwo(float stock, float full, float expected)
            => Assert.Equal(expected, GhostAeroFx.GhostReach(stock, full));

        // catches: fire and glow swapping every frame for a ghost hovering at the limit.
        [Fact]
        public void AGhostHoveringAtTheLimit_SwapsOnce()
        {
            bool drew = true;
            int swaps = 0;
            for (int f = 0; f < 100; f++)
            {
                float distance = 2300f + (f % 2 == 0 ? 8f : -8f);
                bool draws = GhostAeroFx.WithinReach(distance, 0f, GhostAeroFx.ReachFor(2300f, drew));
                if (draws != drew) swaps++;
                drew = draws;
            }
            Assert.Equal(0, swaps);
            Assert.False(GhostAeroFx.WithinReach(2420f, 0f, GhostAeroFx.ReachFor(2300f, true)));
            Assert.False(GhostAeroFx.WithinReach(2301f, 0f, GhostAeroFx.ReachFor(2300f, false)));
            // The floor: 5 % of a short reach is less than 10 m.
            Assert.Equal(110f, GhostAeroFx.ReachFor(100f, true));
        }

        [Theory]
        [InlineData(300f, 0f, 300f)]         // nothing far: the clip stock uses
        [InlineData(300f, 150f, 300f)]
        [InlineData(300f, 2290f, 2390f)]
        [InlineData(2986f, 2290f, 2986f)]
        [InlineData(300f, float.NaN, 300f)]
        public void CopyFarClip_GrowsOnlyWithAFarDrawnGhost(float stock, float farthest, float expected)
            => Assert.Equal(expected, GhostAeroFx.CopyFarClip(stock, farthest));

        [Theory]
        [InlineData(40f, 40f)]
        [InlineData(300f, 300f)]
        [InlineData(2300f, 300f)]
        public void VelocityCamStandoff_IsStocksUpTo300m(float distance, float expected)
            => Assert.Equal(expected, GhostAeroFx.VelocityCamStandoff(distance));

        [Fact]
        public void VelocityCamStandoff_LeavesAnUnknownDistanceToTheBox()
        {
            Assert.True(float.IsNaN(GhostAeroFx.VelocityCamStandoff(float.NaN)));
            Assert.True(float.IsPositiveInfinity(GhostAeroFx.VelocityCamStandoff(float.PositiveInfinity)));
        }

        // --- FullFireRankDistance ---

        [Fact]
        public void RankDistance_IsTheDistanceForAChallenger()
        {
            Assert.Equal(250f, GhostAeroFx.FullFireRankDistance(250f, false));
            Assert.Equal(0f, GhostAeroFx.FullFireRankDistance(-3f, false));
        }

        [Fact]
        public void RankDistance_AnIncumbentLeadsByTheShareOrTheFloor()
        {
            // 15 % of 1000 m beats the 5 m floor.
            Assert.InRange(GhostAeroFx.FullFireRankDistance(1000f, true), 850f - 1e-3f, 850f + 1e-3f);
            // 15 % of 20 m is 3 m; the 5 m floor wins.
            Assert.InRange(GhostAeroFx.FullFireRankDistance(20f, true), 15f - 1e-4f, 15f + 1e-4f);
        }

        [Theory]
        [InlineData(float.NaN)]
        [InlineData(float.PositiveInfinity)]
        public void RankDistance_UnknownRanksLast(float distance)
        {
            Assert.Equal(float.MaxValue, GhostAeroFx.FullFireRankDistance(distance, false));
            Assert.Equal(float.MaxValue, GhostAeroFx.FullFireRankDistance(distance, true));
        }

        // --- SelectNearest ---

        [Fact]
        public void SelectNearest_KeepsTheCapNearest_NearestFirst()
        {
            float[] rank = { 900f, 100f, 700f, 50f, 800f, 300f, 600f, 200f };
            int[] chosen = new int[4];
            int picked = GhostAeroFx.SelectNearest(rank, rank.Length, 4, chosen);
            Assert.Equal(4, picked);
            Assert.Equal(new[] { 3, 1, 7, 5 }, chosen);
        }

        [Fact]
        public void SelectNearest_FewerCandidatesThanTheCapKeepsThemAll()
        {
            float[] rank = { 40f, 10f, 0f, 0f };
            int[] chosen = new int[4];
            int picked = GhostAeroFx.SelectNearest(rank, 2, 4, chosen);
            Assert.Equal(2, picked);
            Assert.Equal(1, chosen[0]);
            Assert.Equal(0, chosen[1]);
        }

        [Fact]
        public void SelectNearest_TiesKeepTheLowerIndex()
        {
            float[] rank = { 5f, 5f, 5f, 5f, 5f };
            int[] chosen = new int[4];
            Assert.Equal(4, GhostAeroFx.SelectNearest(rank, rank.Length, 4, chosen));
            Assert.Equal(new[] { 0, 1, 2, 3 }, chosen);
        }

        [Fact]
        public void SelectNearest_ClampsToTheBuffers()
        {
            float[] rank = { 3f, 2f, 1f };
            int[] chosen = new int[2];
            Assert.Equal(2, GhostAeroFx.SelectNearest(rank, 10, 4, chosen));
            Assert.Equal(new[] { 2, 1 }, chosen);
            Assert.Equal(0, GhostAeroFx.SelectNearest(rank, 0, 4, chosen));
            Assert.Equal(0, GhostAeroFx.SelectNearest(rank, 3, 0, chosen));
            Assert.Equal(0, GhostAeroFx.SelectNearest(null, 3, 4, chosen));
            Assert.Equal(0, GhostAeroFx.SelectNearest(rank, 3, 4, null));
        }

        // --- the selection over frames, as GhostAeroFxRenderer.SelectFullFire runs it ---

        /// <summary>
        /// One frame of the renderer's selection: ranks each ghost by its distance (with the lead
        /// when it drew last frame), keeps the cap nearest and returns the drawn set.
        /// </summary>
        private static HashSet<int> Frame(float[] distances, HashSet<int> drewLastFrame)
        {
            var rank = new float[distances.Length];
            for (int i = 0; i < distances.Length; i++)
                rank[i] = GhostAeroFx.FullFireRankDistance(distances[i], drewLastFrame.Contains(i));
            var chosen = new int[GhostAeroFx.FullFireCap];
            int picked = GhostAeroFx.SelectNearest(rank, rank.Length, GhostAeroFx.FullFireCap, chosen);
            var drawn = new HashSet<int>();
            for (int k = 0; k < picked; k++) drawn.Add(chosen[k]);
            return drawn;
        }

        [Fact]
        public void Selection_TwoGhostsSwappingRankByALittleDoNotFlicker()
        {
            // Ghosts 0..3 hold the slots; ghost 4 trails ghost 3 by about 1 % and keeps
            // overtaking it by about 1 % on alternate frames.
            var drawn = Frame(new[] { 100f, 150f, 200f, 1000f, 1010f }, new HashSet<int>());
            Assert.Equal(new HashSet<int> { 0, 1, 2, 3 }, drawn);
            for (int f = 0; f < 40; f++)
            {
                bool swap = (f & 1) == 0;
                float d3 = swap ? 1010f : 1000f;
                float d4 = swap ? 1000f : 1010f;
                drawn = Frame(new[] { 100f, 150f, 200f, d3, d4 }, drawn);
                Assert.Equal(new HashSet<int> { 0, 1, 2, 3 }, drawn);
            }
        }

        [Fact]
        public void Selection_AClearlyNearerChallengerTakesTheSlotOnce()
        {
            var drawn = Frame(new[] { 100f, 150f, 200f, 1000f, 1500f }, new HashSet<int>());
            Assert.Equal(new HashSet<int> { 0, 1, 2, 3 }, drawn);
            // Ghost 4 closes to 800 m: ahead of ghost 3's 850 m incumbent rank, so it wins.
            drawn = Frame(new[] { 100f, 150f, 200f, 1000f, 800f }, drawn);
            Assert.Equal(new HashSet<int> { 0, 1, 2, 4 }, drawn);
            // Ghost 3 drifting back to 900 m does not take it back (800 m leads by 120 m now).
            drawn = Frame(new[] { 100f, 150f, 200f, 900f, 800f }, drawn);
            Assert.Equal(new HashSet<int> { 0, 1, 2, 4 }, drawn);
        }

        [Fact]
        public void Selection_FourOrFewerCandidatesAllDraw()
        {
            var drawn = Frame(new[] { 5000f, 10f, 60000f }, new HashSet<int>());
            Assert.Equal(new HashSet<int> { 0, 1, 2 }, drawn);
        }

        // --- DecideGlow ---

        [Fact]
        public void DecideGlow_DistanceAndCapLosersGlow()
        {
            foreach (var decision in new[] { GhostAeroSheathDecision.OutOfReach, GhostAeroSheathDecision.OverCap })
            {
                Assert.True(GhostAeroFx.DecideGlow(decision, 3, false), decision.ToString());
                Assert.False(GhostAeroFx.DecideGlow(decision, 0, false), decision.ToString());
                Assert.False(GhostAeroFx.DecideGlow(decision, 3, true), decision.ToString());
            }
        }

        [Fact]
        public void DecideGlow_EveryOtherDecisionDrawsNoGlow()
        {
            foreach (GhostAeroSheathDecision d in System.Enum.GetValues(typeof(GhostAeroSheathDecision)))
            {
                if (d == GhostAeroSheathDecision.OutOfReach || d == GhostAeroSheathDecision.OverCap) continue;
                Assert.False(GhostAeroFx.DecideGlow(d, 3, false), d.ToString());
            }
        }

        // --- GlowTint / GlowHalfSize ---

        [Fact]
        public void GlowTint_IsTheFireColourScaledByTheScalarAndTheBrightness()
        {
            var fire = new Color(1f, 0.5f, 0.25f, 1f);
            Color t = GhostAeroFx.GlowTint(fire, 0.5f);
            float k = 0.5f * GhostAeroFx.GlowBrightness;
            Assert.InRange(t.r, k - 1e-6f, k + 1e-6f);
            Assert.InRange(t.g, 0.5f * k - 1e-6f, 0.5f * k + 1e-6f);
            Assert.InRange(t.b, 0.25f * k - 1e-6f, 0.25f * k + 1e-6f);
            Assert.InRange(t.a, k - 1e-6f, k + 1e-6f);
        }

        [Fact]
        public void GlowTint_ClampsTheScalarAndIsDarkAtZero()
        {
            Color zero = GhostAeroFx.GlowTint(Color.white, 0f);
            Assert.Equal(0f, zero.a);
            Assert.Equal(0f, zero.r);
            Color over = GhostAeroFx.GlowTint(Color.white, 3f);
            Assert.InRange(over.a, GhostAeroFx.GlowBrightness - 1e-6f, GhostAeroFx.GlowBrightness + 1e-6f);
        }

        [Theory]
        [InlineData(4f, 4f)]
        [InlineData(0.2f, 1f)]
        [InlineData(float.NaN, 1f)]
        public void GlowHalfSize_IsTheRadiusTimesTheFactor_AtLeastOneMetre(float radius, float baseRadius)
        {
            float expected = baseRadius * GhostAeroFx.GlowRadiusFactor;
            Assert.InRange(GhostAeroFx.GlowHalfSize(radius), expected - 1e-5f, expected + 1e-5f);
        }

        // The renderer needs Unity, so the calls that carry the reach into the frame are read from
        // the source. catches: the limit or the copy cameras' far clip put back to stock's 300 m
        // (every pure cell above stays green then).
        [Fact]
        public void TheFrame_DrawsOutToTheReach()
        {
            string drive = MethodBody("GhostAeroFxRenderer.cs", "private void DriveFrame()");
            int at = -1;
            foreach (string call in new[]
            {
                "float stockReach = GhostAeroFx.StockReach(flightCamera.Distance);",
                "float reach = GhostAeroFx.GhostReach(stockReach, FullFireReachOverrideForTesting ?? GhostAeroFx.FullFireReachMeters);",
                "CollectMaskCandidates(stockOn, cameraPos, stockReach)",
                "EvaluateOffers(cameraPos, reach, ",
                "farthestDrawn = Mathf.Max(farthestDrawn, e.distance + e.bounds.extents.magnitude);",
                "DriveCameras(mainCamera, GhostAeroFx.CopyFarClip(stockReach, farthestDrawn));",
            })
            {
                int found = drive.IndexOf(call, at + 1, StringComparison.Ordinal);
                Assert.True(found > at, "missing or out of order in DriveFrame: " + call);
                at = found;
            }
            // Nothing writes the two numbers between.
            Assert.Equal(1, Occurrences(drive, "reach = "));
            Assert.Equal(1, Occurrences(drive, "stockReach = "));

            string evaluate = MethodBody("GhostAeroFxRenderer.FireCap.cs", "private int EvaluateOffers(");
            Assert.Contains("GhostAeroFx.WithinReach(distance, radius, GhostAeroFx.ReachFor(reach, drewLastFrame))", evaluate);
            Assert.Contains("DecideSheath(o.fx, mapView, thermalDebug, detailLevel, ready, inReach, ", evaluate);
            Assert.Equal(0, Occurrences(evaluate, "reach = "));

            string cameras = MethodBody("GhostAeroFxRenderer.cs", "private void DriveCameras(");
            Assert.Contains("depthCamera.farClipPlane = farClip;", cameras);
            Assert.Contains("fxCamera.farClipPlane = farClip;", cameras);
        }

        private static int Occurrences(string text, string part)
            => (text.Length - text.Replace(part, "").Length) / part.Length;

        /// <summary>The method's text, comments dropped and white space runs made one space.</summary>
        private static string MethodBody(string file, string signature)
        {
            string src = SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                "..", "..", "..", "..", "..", "Source", "Parsek", "Ghost", file))).Replace("\r\n", "\n");
            int start = src.IndexOf(signature, StringComparison.Ordinal);
            Assert.True(start > 0, signature + " not found in " + file);
            int end = src.IndexOf("\n        }\n", start, StringComparison.Ordinal);
            string body = Regex.Replace(src.Substring(start, end - start), "//[^\n]*", "");
            return Regex.Replace(body, "\\s+", " ");
        }
    }
}
