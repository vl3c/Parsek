using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Parsek.TestCommands;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The FrameProbe's stock-cost timers (todo MAP-ICON-FRAME-COST, third round): the
    /// accumulator <see cref="StockCostProbe"/>, the fold into the <c>frameprobe</c> line
    /// (<see cref="TestCommandFrameProbe.ApplyStockTotals"/>), the key table, the target table
    /// of <see cref="StockCostTimers"/> against the stock signatures, and the source rules
    /// that keep the window's dynamic patches off Parsek's static ones.
    /// </summary>
    [Collection("Sequential")]
    public class StockCostProbeTests : IDisposable
    {
        public StockCostProbeTests()
        {
            StockCostProbe.Disarm();
        }

        public void Dispose()
        {
            StockCostProbe.Disarm();
        }

        // ----- the accumulator -----

        [Fact]
        public void Record_Unarmed_IsANoOp()
        {
            Assert.False(StockCostProbe.Armed);
            StockCostProbe.Record(StockCostTimer.VesselUpdate, StockCostProbe.Stamp(), true);
            StockCostTotals t = StockCostProbe.Snapshot();
            Assert.Equal(0L, t.AllCalls[(int)StockCostTimer.VesselUpdate]);
            Assert.Equal(0L, t.GhostCalls[(int)StockCostTimer.VesselUpdate]);
        }

        [Fact]
        public void Record_Armed_GhostCallsAddToBothBuckets_OthersToAllOnly()
        {
            StockCostProbe.Arm();
            StockCostProbe.Record(StockCostTimer.VesselUpdate, StockCostProbe.Stamp(), true);
            StockCostProbe.Record(StockCostTimer.VesselUpdate, StockCostProbe.Stamp(), false);
            StockCostProbe.Record(StockCostTimer.VesselUpdate, StockCostProbe.Stamp(), true);
            StockCostProbe.Record(StockCostTimer.VesselUpdate, 0L, true); // no start stamp
            StockCostTotals t = StockCostProbe.Snapshot();
            Assert.Equal(3L, t.AllCalls[(int)StockCostTimer.VesselUpdate]);
            Assert.Equal(2L, t.GhostCalls[(int)StockCostTimer.VesselUpdate]);
            Assert.True(t.AllMs[(int)StockCostTimer.VesselUpdate] >= t.GhostMs[(int)StockCostTimer.VesselUpdate]);
        }

        [Fact]
        public void Record_Singleton_NeverFillsAGhostBucket()
        {
            StockCostProbe.Arm();
            StockCostProbe.Record(StockCostTimer.CanvasUpdate, StockCostProbe.Stamp(), true);
            StockCostTotals t = StockCostProbe.Snapshot();
            Assert.Equal(1L, t.AllCalls[(int)StockCostTimer.CanvasUpdate]);
            Assert.Equal(0L, t.GhostCalls[(int)StockCostTimer.CanvasUpdate]);
        }

        [Fact]
        public void Record_IsInclusive_AnOuterCallCoversTheInnerOne()
        {
            StockCostProbe.Arm();
            long outer = StockCostProbe.Stamp();
            SpinTicks(20000);
            long inner = StockCostProbe.Stamp();
            SpinTicks(200000);
            StockCostProbe.Record(StockCostTimer.UpdateSpline, inner, true);
            StockCostProbe.Record(StockCostTimer.DrawOrbit, outer, true);
            StockCostTotals t = StockCostProbe.Snapshot();
            // Inclusive: the outer call reads at least the inner call's time (self time would
            // read it at about a tenth).
            Assert.True(t.GhostMs[(int)StockCostTimer.DrawOrbit] >= t.GhostMs[(int)StockCostTimer.UpdateSpline]);
        }

        [Fact]
        public void ClearTotals_KeepsTheTimersOn_DisarmTurnsThemOff()
        {
            StockCostProbe.SetTimerOn(StockCostTimer.NodeUpdate, true);
            StockCostProbe.Arm();
            StockCostProbe.Record(StockCostTimer.NodeUpdate, StockCostProbe.Stamp(), true);
            StockCostProbe.ClearTotals();
            StockCostTotals t = StockCostProbe.Snapshot();
            Assert.Equal(0L, t.AllCalls[(int)StockCostTimer.NodeUpdate]);
            Assert.True(t.On[(int)StockCostTimer.NodeUpdate]);
            Assert.True(StockCostProbe.Armed);

            StockCostProbe.Disarm();
            Assert.False(StockCostProbe.Armed);
            Assert.False(StockCostProbe.IsTimerOn(StockCostTimer.NodeUpdate));
        }

        [Fact]
        public void Names_MatchTheEnum_AndTheCountsHold()
        {
            Assert.Equal(StockCostProbe.TimerCount, StockCostProbe.Names.Length);
            Assert.Equal(StockCostProbe.TimerCount, Enum.GetValues(typeof(StockCostTimer)).Length);
            for (int i = 0; i < StockCostProbe.TimerCount; i++)
                Assert.Equal(Enum.GetName(typeof(StockCostTimer), i), StockCostProbe.Names[i]);
            Assert.True(StockCostProbe.EntryCount <= StockCostProbe.PerVesselCount);
            Assert.True(StockCostProbe.PerVesselCount <= StockCostProbe.TimerCount);
            Assert.Equal((int)StockCostTimer.DrawOrbit, StockCostProbe.EntryCount);
            Assert.Equal((int)StockCostTimer.MapUpdate, StockCostProbe.PerVesselCount);
        }

        // ----- the key table and the fold -----

        [Fact]
        public void LineKeys_StockTail_IsComposedFromTheTimerNames()
        {
            string[] keys = TestCommandFrameProbe.LineKeys;
            Assert.Equal("probedMsAvg", keys[TestCommandFrameProbe.FirstStockKey - 1]);
            Assert.Equal(TestCommandFrameProbe.FirstStockKey + TestCommandFrameProbe.StockKeyCount, keys.Length);
            var expected = new List<string>();
            for (int t = 0; t < StockCostProbe.TimerCount; t++)
            {
                var timer = (StockCostTimer)t;
                if (t < StockCostProbe.PerVesselCount)
                {
                    expected.Add(TestCommandFrameProbe.StockKey(timer, "GhostMsAvg"));
                    expected.Add(TestCommandFrameProbe.StockKey(timer, "GhostCallsAvg"));
                }
                expected.Add(TestCommandFrameProbe.StockKey(timer, "AllMsAvg"));
                expected.Add(TestCommandFrameProbe.StockKey(timer, "AllCallsAvg"));
            }
            expected.Add("stkEntryGhostMsAvg");
            expected.Add("stkEntryAllMsAvg");
            expected.Add("stkTimers");
            Assert.Equal(expected, keys.Skip(TestCommandFrameProbe.FirstStockKey).ToList());
        }

        [Fact]
        public void ApplyStockTotals_AveragesOverEveryFrame_SumsTheEntryTimersOnly_OffIsNa()
        {
            var totals = new StockCostTotals();
            Set(totals, StockCostTimer.OrbitRenderer, ghostMs: 40.0, ghostCalls: 972, allMs: 48.0, allCalls: 1000);
            Set(totals, StockCostTimer.PrecalcFixed, ghostMs: 8.0, ghostCalls: 486, allMs: 10.0, allCalls: 500);
            // Inner: inside OrbitRenderer, never added to the entry sum.
            Set(totals, StockCostTimer.DrawOrbit, ghostMs: 30.0, ghostCalls: 972, allMs: 34.0, allCalls: 1000);
            Set(totals, StockCostTimer.CanvasUpdate, ghostMs: 0.0, ghostCalls: 0, allMs: 6.0, allCalls: 4);
            // VesselUpdate left off: n/a.
            var samples = new FrameProbeSamples(4);
            for (int i = 0; i < 4; i++)
                samples.Add(40.0, 243, 0, null, null);
            FrameProbeSummary s = samples.Summarize();
            TestCommandFrameProbe.ApplyStockTotals(s, totals, s.Frames);

            Assert.Equal(10.0, s.StockGhostMsAvg[(int)StockCostTimer.OrbitRenderer].Value, 9);
            Assert.Equal(243.0, s.StockGhostCallsAvg[(int)StockCostTimer.OrbitRenderer].Value, 9);
            Assert.Equal(12.0, s.StockAllMsAvg[(int)StockCostTimer.OrbitRenderer].Value, 9);
            Assert.Equal(250.0, s.StockAllCallsAvg[(int)StockCostTimer.OrbitRenderer].Value, 9);
            Assert.Null(s.StockAllMsAvg[(int)StockCostTimer.VesselUpdate]);
            Assert.Null(s.StockGhostCallsAvg[(int)StockCostTimer.VesselUpdate]);
            Assert.Null(s.StockGhostMsAvg[(int)StockCostTimer.CanvasUpdate]);
            Assert.Equal(1.5, s.StockAllMsAvg[(int)StockCostTimer.CanvasUpdate].Value, 9);
            Assert.Equal(12.0, s.StockEntryGhostMsAvg.Value, 9);  // (40 + 8) / 4
            Assert.Equal(14.5, s.StockEntryAllMsAvg.Value, 9);    // (48 + 10) / 4
            Assert.Equal(4, s.StockTimersOn);

            string line = TestCommandFrameProbe.FormatLine(
                TestCommandFrameProbe.BuildFields("all-on", 4, "FLIGHT", true, s, 0));
            Assert.Contains(" probedMsAvg=0.000 stkOrbitRendererGhostMsAvg=10.000 "
                + "stkOrbitRendererGhostCallsAvg=243.0 stkOrbitRendererAllMsAvg=12.000 "
                + "stkOrbitRendererAllCallsAvg=250.0 stkVesselUpdateGhostMsAvg=n/a "
                + "stkVesselUpdateGhostCallsAvg=n/a stkVesselUpdateAllMsAvg=n/a "
                + "stkVesselUpdateAllCallsAvg=n/a ", line);
            Assert.Contains(" stkDrawOrbitGhostMsAvg=7.500 stkDrawOrbitGhostCallsAvg=243.0 ", line);
            Assert.EndsWith(" stkCanvasUpdateAllMsAvg=1.500 stkCanvasUpdateAllCallsAvg=1.0 "
                + "stkEntryGhostMsAvg=12.000 stkEntryAllMsAvg=14.500 stkTimers=4", line);
        }

        [Fact]
        public void ApplyStockTotals_NoEntryTimerOn_EntrySumsAreNa()
        {
            var totals = new StockCostTotals();
            Set(totals, StockCostTimer.UpdateSpline, 1.0, 2, 1.0, 2);
            var samples = new FrameProbeSamples(1);
            samples.Add(16.0, 0, 0, null, null);
            FrameProbeSummary s = samples.Summarize();
            TestCommandFrameProbe.ApplyStockTotals(s, totals, s.Frames);
            Assert.Null(s.StockEntryGhostMsAvg);
            Assert.Null(s.StockEntryAllMsAvg);
            Assert.Equal(1, s.StockTimersOn);
            // No frames, no totals or no summary: nothing changes, nothing throws.
            TestCommandFrameProbe.ApplyStockTotals(s, null, 1);
            TestCommandFrameProbe.ApplyStockTotals(null, totals, 1);
            var empty = new FrameProbeSamples(1).Summarize();
            TestCommandFrameProbe.ApplyStockTotals(empty, totals, empty.Frames);
            Assert.Equal(0, empty.StockTimersOn);
        }

        [Fact]
        public void BuildFields_NoStockWindow_EveryStockValueIsNa_AndNoTimersOn()
        {
            List<KeyValuePair<string, string>> fields = TestCommandFrameProbe.BuildFields(
                "x", 30, "FLIGHT", true, null, 0);
            Assert.Equal(TestCommandFrameProbe.LineKeys.Length, fields.Count);
            for (int i = TestCommandFrameProbe.FirstStockKey; i < fields.Count - 1; i++)
                Assert.Equal("n/a", fields[i].Value);
            Assert.Equal("stkTimers", fields[fields.Count - 1].Key);
            Assert.Equal("0", fields[fields.Count - 1].Value);
        }

        // ----- the target table -----

        [Fact]
        public void Targets_OnePerTimerInOrder_EachPostfixExistsWithTheStateParameter()
        {
            StockCostTimers.Target[] targets = StockCostTimers.BuildTargets();
            Assert.Equal(StockCostProbe.TimerCount, targets.Length);
            const BindingFlags Flags = BindingFlags.Static | BindingFlags.NonPublic;
            for (int i = 0; i < targets.Length; i++)
            {
                Assert.Equal((StockCostTimer)i, targets[i].Timer);
                MethodInfo postfix = typeof(StockCostTimers).GetMethod(targets[i].Postfix, Flags);
                Assert.NotNull(postfix);
                ParameterInfo[] ps = postfix.GetParameters();
                Assert.Equal("__state", ps[ps.Length - 1].Name);
                Assert.Equal(typeof(long), ps[ps.Length - 1].ParameterType);
                // A per-vessel timer reads its instance; a singleton has none.
                Assert.Equal(i < StockCostProbe.PerVesselCount ? 2 : 1, ps.Length);
                if (i < StockCostProbe.PerVesselCount)
                    Assert.Equal("__instance", ps[0].Name);
            }
            MethodInfo prefix = typeof(StockCostTimers).GetMethod("TimingPrefix", Flags);
            Assert.NotNull(prefix);
            Assert.True(prefix.GetParameters()[0].IsOut);
            Assert.Equal("__state", prefix.GetParameters()[0].Name);
        }

        [Fact]
        public void Targets_EveryStockMethodResolvesAgainstTheReferencedGame_AndPostfixInstanceTypeFits()
        {
            const BindingFlags Flags = BindingFlags.Static | BindingFlags.NonPublic;
            foreach (StockCostTimers.Target t in StockCostTimers.BuildTargets())
            {
                MethodBase original = t.Resolve();
                Assert.True(original != null, t.Describe + " did not resolve");
                Assert.False(original.IsStatic && (int)t.Timer < StockCostProbe.PerVesselCount,
                    t.Describe + " is static but has a ghost bucket");
                MethodInfo postfix = typeof(StockCostTimers).GetMethod(t.Postfix, Flags);
                ParameterInfo[] ps = postfix.GetParameters();
                if (ps.Length == 2)
                    Assert.True(ps[0].ParameterType.IsAssignableFrom(original.DeclaringType),
                        t.Describe + ": __instance " + ps[0].ParameterType.Name);
            }
        }

        // ----- the source rules -----

        [Fact]
        public void Source_TimersAreNeverAStartupPatch_AndRemoveOnlyTheirOwnMethods()
        {
            string text = File.ReadAllText(Path.Combine(RepoRoot(), "Source", "Parsek", "Diagnostics",
                "StockCostTimers.cs"));
            string code = StripLineComments(text);
            // A [HarmonyPatch] class would be applied by ParsekHarmony's startup sweep.
            Assert.DoesNotContain("[HarmonyPatch", code);
            // UnpatchAll / Unpatch by type under the shared id would strip Parsek's own patches.
            Assert.DoesNotContain("UnpatchAll", code);
            Assert.DoesNotContain("HarmonyPatchType", code);
            Assert.Contains("harmony.Unpatch(original, applied[i].Value);", code);
            Assert.Contains("harmony.Unpatch(original, prefix);", code);
            Assert.Contains("new Harmony(ParsekHarmony.HarmonyId)", code);
            Assert.Contains("priority = Priority.First", code);
            Assert.Contains("priority = Priority.Last", code);
            Assert.Equal("com.parsek.mod", ParsekHarmony.HarmonyId);
        }

        [Fact]
        public void Source_TheWindowPutsTheTimersOnAtArmAndTakesThemOffAtClose()
        {
            string text = StripLineComments(File.ReadAllText(Path.Combine(RepoRoot(), "Source", "Parsek",
                "TestCommands", "ParsekTestCommandAddon.FrameProbe.cs")));
            int arm = text.IndexOf("private void FrameProbeImpl(", StringComparison.Ordinal);
            int reset = text.IndexOf("private void ResetFrameProbeState()", StringComparison.Ordinal);
            Assert.True(arm >= 0 && reset >= 0);
            Assert.True(text.IndexOf("InstallStockCostTimers(label);", arm, StringComparison.Ordinal) > arm);
            Assert.True(text.IndexOf("RemoveStockCostTimers();", reset, StringComparison.Ordinal) > reset);
            Assert.Contains("StockCostTimers.Install(failed)", text);
            Assert.Contains("StockCostTimers.Remove(failed)", text);
        }

        private static void Set(StockCostTotals t, StockCostTimer timer, double ghostMs, long ghostCalls,
            double allMs, long allCalls)
        {
            int i = (int)timer;
            t.On[i] = true;
            t.GhostMs[i] = ghostMs;
            t.GhostCalls[i] = ghostCalls;
            t.AllMs[i] = allMs;
            t.AllCalls[i] = allCalls;
        }

        private static string RepoRoot()
        {
            string dir = AppDomain.CurrentDomain.BaseDirectory;
            return Path.GetFullPath(Path.Combine(dir, "..", "..", "..", "..", ".."));
        }

        private static string StripLineComments(string text)
        {
            var lines = text.Replace("\r\n", "\n").Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                int c = lines[i].IndexOf("//", StringComparison.Ordinal);
                if (c >= 0) lines[i] = lines[i].Substring(0, c);
            }
            return string.Join("\n", lines);
        }

        private static void SpinTicks(long ticks)
        {
            long until = System.Diagnostics.Stopwatch.GetTimestamp() + ticks;
            while (System.Diagnostics.Stopwatch.GetTimestamp() < until) { }
        }
    }
}
