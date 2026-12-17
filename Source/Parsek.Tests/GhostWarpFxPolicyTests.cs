using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Owner ruling 2026-12-02: a ghost's steady effects (engine flames and smoke, RCS jets, the
    /// reentry fire and glow, engine sound) show at every warp the ghost is drawn at; the one-off
    /// effects (staging puffs, part explosions, launch dust, the splash) keep the 10x gate. The
    /// frame's FX flag now carries only the steady rule, so these cells also pin that every
    /// one-off effect still reads its own warp gate.
    /// </summary>
    [Collection("Sequential")]
    public class GhostWarpFxPolicyTests
    {
        [Theory]
        [InlineData(1f)]
        [InlineData(4f)]
        [InlineData(10f)]
        [InlineData(50f)]
        [InlineData(100f)]
        [InlineData(1000f)]
        [InlineData(100000f)]
        [InlineData(float.MaxValue)]
        public void SteadyFx_ShowAtEveryWarp(float warpRate)
        {
            Assert.False(GhostPlaybackLogic.ShouldSuppressSteadyFx(warpRate));
        }

        [Theory]
        [InlineData(10f, false)]
        [InlineData(50f, true)]
        [InlineData(100f, true)]
        public void OneOffFx_KeepThe10xGate(float warpRate, bool suppressed)
        {
            Assert.Equal(suppressed, GhostPlaybackLogic.ShouldSuppressVisualFx(warpRate));
        }

        [Theory]
        [InlineData(1f, "Ghost FX warp policy: warp=1x steadyFx=on oneOffFx=on meshes=all")]
        [InlineData(10f, "Ghost FX warp policy: warp=10x steadyFx=on oneOffFx=on meshes=all")]
        [InlineData(50f, "Ghost FX warp policy: warp=50x steadyFx=on oneOffFx=off meshes=all")]
        [InlineData(100f, "Ghost FX warp policy: warp=100x steadyFx=on oneOffFx=off meshes=watched-or-parked")]
        [InlineData(1000f, "Ghost FX warp policy: warp=1000x steadyFx=on oneOffFx=off meshes=watched-or-parked")]
        public void PolicyLine_NamesWhatEachRateDraws(float warpRate, string expected)
        {
            Assert.Equal(expected, GhostPlaybackEngine.FormatWarpFxPolicy(warpRate));
        }

        [Fact]
        public void PolicyLine_IsCultureInvariant()
        {
            CultureInfo prior = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");
                Assert.Contains("warp=2.5x ", GhostPlaybackEngine.FormatWarpFxPolicy(2.5f));
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = prior;
            }
        }

        [Fact]
        public void PolicyLine_PrintsPolicyChangesAndSettledRates_NotTheStepsOfARamp()
        {
            var lines = new List<string>();
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line =>
            {
                if (line.Contains("Ghost FX warp policy"))
                    lines.Add(line);
            };
            ParsekLog.VerboseOverrideForTesting = true;
            try
            {
                var engine = new GhostPlaybackEngine(null);
                // 1x held, a ramp to 50x a step a frame, 50x held, then straight to 100x and back.
                foreach (float rate in new[] { 1f, 1f, 1f, 1.2f, 4f, 9.7f, 10.4f, 23f, 41f, 50f, 50f, 50f, 100f, 100f, 1f, 1f })
                    engine.NoteWarpFxPolicy(rate);
            }
            finally
            {
                ParsekLog.ResetTestOverrides();
                ParsekLog.SuppressLogging = true;
            }

            Assert.Equal(new[] { 1f, 10.4f, 50f, 100f, 1f }, System.Array.ConvertAll(lines.ToArray(), RateOf));
        }

        private static float RateOf(string line)
        {
            int at = line.IndexOf("warp=", System.StringComparison.Ordinal) + 5;
            return float.Parse(line.Substring(at, line.IndexOf('x', at) - at), CultureInfo.InvariantCulture);
        }

        private static string GhostSource(string file)
            => PartParityStateRulesTests.StripComments(File.ReadAllText(Path.Combine(
                SyntheticRecordingTests.ResolveProjectRoot(), "Source", "Parsek", "Ghost", file)));

        private static int Count(string text, string token)
        {
            int n = 0, at = 0;
            while ((at = text.IndexOf(token, at, System.StringComparison.Ordinal)) >= 0) { n++; at += token.Length; }
            return n;
        }

        [Fact]
        public void FrameFlagAndReentryFire_ReadTheSteadyRule()
        {
            string engine = GhostSource("GhostPlaybackEngine.cs");
            Assert.Contains("bool suppressVisualFx = GhostPlaybackLogic.ShouldSuppressSteadyFx(ctx.warpRate);", engine);
            Assert.DoesNotContain("ShouldSuppressVisualFx(ctx.warpRate)", engine);

            string reentry = GhostSource("GhostPlaybackEngine.ReentryFx.cs");
            Assert.Equal(2, Count(reentry, "GhostPlaybackLogic.ShouldSuppressSteadyFx(warpRate)"));
            Assert.Equal(0, Count(reentry, "ShouldSuppressVisualFx("));
        }

        [Fact]
        public void EveryOneOffEffect_KeepsItsOwnWarpGate()
        {
            var gates = new Dictionary<string, string>
            {
                // the decouple burst and the part explosion
                { "GhostPlaybackLogic.PartEvents.cs", "if (ShouldSuppressVisualFx(TimeWarp.CurrentRate)) return;" },
                { "GhostPlaybackEngine.LaunchDust.cs", "if (GhostPlaybackLogic.ShouldSuppressVisualFx(warpRate))" },
                // the crash explosion (owner ruling L2 lets an in-view one through)
                { "GhostPlaybackEngine.SpawnDestroy.cs", "GhostPlaybackLogic.ShouldPlayExplosionFx(" },
                { "GhostPlaybackEngine.Splash.cs", "&& !GhostPlaybackLogic.ShouldSuppressVisualFx(lastFrameWarpRate);" },
            };
            foreach (KeyValuePair<string, string> kv in gates)
                Assert.True(GhostSource(kv.Key).Contains(kv.Value), kv.Key + " lost its one-off warp gate: " + kv.Value);
            Assert.Equal(2, Count(GhostSource("GhostPlaybackLogic.PartEvents.cs"),
                "if (ShouldSuppressVisualFx(TimeWarp.CurrentRate)) return;"));
        }
    }
}
