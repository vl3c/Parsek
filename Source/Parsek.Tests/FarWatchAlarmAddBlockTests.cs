using System;
using System.IO;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The stock Alarm Clock's add button during a far watch (design-far-watch.md 12.1, D1):
    /// greyed with stock's own reason line and blocked on the click by one predicate.
    /// </summary>
    [Collection("Sequential")]
    public class FarWatchAlarmAddBlockTests : IDisposable
    {
        private readonly System.Collections.Generic.List<string> lines = new System.Collections.Generic.List<string>();

        public FarWatchAlarmAddBlockTests()
        {
            ParsekLog.ResetRateLimitsForTesting();
            ParsekLog.TestSinkForTesting = line => lines.Add(line);
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
        }

        // catches: a vessel-bound alarm added during a far watch (bound to the drone and deleted
        // with it), a non-vessel alarm (transfer window, raw) greyed for nothing, an edit of an
        // existing alarm greyed, or the block left on after the watch.
        [Theory]
        [InlineData(true, true, true, true, true)]
        [InlineData(false, true, true, true, false)]
        [InlineData(true, false, true, true, false)]
        [InlineData(true, true, false, true, false)]
        [InlineData(true, true, true, false, false)]
        public void ShouldBlock_VesselBoundAddDuringAFarWatch(bool running, bool hasAlarm, bool requiresVessel,
            bool addMode, bool want)
        {
            Assert.Equal(want, FarWatchAlarmAddBlock.ShouldBlock(running, hasAlarm, requiresVessel, addMode));
        }

        // catches: stock's own refusal reason overwritten, or ours repeated on the line.
        [Fact]
        public void WarningText_OursAloneOrAfterStocks()
        {
            const string ours = "Stop watching first ([ or ])";
            Assert.Equal(ours, FarWatchAlarmAddBlock.BuildWarningText(false, "stale"));
            Assert.Equal(ours, FarWatchAlarmAddBlock.BuildWarningText(true, ""));
            Assert.Equal("No maneuver node\n" + ours, FarWatchAlarmAddBlock.BuildWarningText(true, "No maneuver node"));
            Assert.Equal("No maneuver node\n" + ours,
                FarWatchAlarmAddBlock.BuildWarningText(true, "No maneuver node\n" + ours));
        }

        // catches: a rewatch's greyed Add telling the player [ or ] would end the watch (they
        // step through the mission's vessels there; owner ruling 2026-12-09 22:50Z).
        [Fact]
        public void WarningText_InARewatch_IsTheRewatchText()
        {
            Assert.Equal("Not available while rewatching", FarWatchAlarmAddBlock.BuildWarningText(false, "stale", true));
            Assert.Equal("No maneuver node\nNot available while rewatching",
                FarWatchAlarmAddBlock.BuildWarningText(true, "No maneuver node", true));
        }

        // catches: a block with no log line, or stock's add skipped when nothing blocks it.
        [Fact]
        public void RunStockAdd_RefusesAndLogsOnlyWhenBlocked()
        {
            Assert.True(FarWatchAlarmAddBlock.RunStockAdd(false, "AlarmTypeManeuver"));
            Assert.DoesNotContain(lines, l => l.Contains("alarm add refused"));
            Assert.False(FarWatchAlarmAddBlock.RunStockAdd(true, "AlarmTypeManeuver"));
            Assert.Contains(lines, l => l.Contains("[FarWatch]")
                && l.Contains("alarm add refused during the far watch type=AlarmTypeManeuver (stop watching first)"));
        }

        // catches: the mark and the click-block reading different predicates (D1), or a patch
        // without the game-mode gate.
        [Fact]
        public void MarkAndBlock_ReadOnePredicate()
        {
            string root = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                "..", "..", "..", "..", "..", "Source", "Parsek"));
            string src = SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(Path.Combine(root, "Patches", "FarWatchAlarmAddPatch.cs")));
            Assert.Contains("[HarmonyPatch(typeof(AlarmClockUIAddPane), \"LateUpdate\")]", src);
            Assert.Contains("[HarmonyPatch(typeof(AlarmClockUIAddPane), \"AddAlarm\")]", src);
            int first = src.IndexOf("FarWatchAlarmAddPane.IsBlocked(__instance, out typeName)", StringComparison.Ordinal);
            int second = src.IndexOf("FarWatchAlarmAddPane.IsBlocked(__instance, out typeName)", first + 1, StringComparison.Ordinal);
            Assert.True(first >= 0 && second > first);
            Assert.Contains("FarWatchAlarmAddBlock.ShouldBlock(running, true, alarm.RequiresVessel(),", src);
            Assert.Contains("CheckInert(\"FarWatchAlarmAddGreyPatch.Postfix\")", src);
            Assert.Contains("CheckInert(\"FarWatchAlarmAddClickPatch.Prefix\")", src);
        }

        // catches: a stock rename of the private members the patches name (Harmony would then
        // fail to patch, or the field refs would read nothing).
        [Fact]
        public void StockMembers_Exist()
        {
            var t = typeof(KSP.UI.AlarmClockUIAddPane);
            const System.Reflection.BindingFlags all = System.Reflection.BindingFlags.Instance
                | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
            Assert.NotNull(t.GetMethod("LateUpdate", all));
            Assert.NotNull(t.GetMethod("AddAlarm", all, null, Type.EmptyTypes, null));
            Assert.Equal(typeof(AlarmTypeBase), t.GetField("currentAlarmObject", all).FieldType);
            Assert.Equal(typeof(KSP.UI.AlarmUIDisplayMode), t.GetField("displayMode", all).FieldType);
            Assert.NotNull(t.GetField("addAlarmButton", all));
            Assert.NotNull(t.GetField("alarmAddWarning", all));
            Assert.NotNull(typeof(AlarmTypeBase).GetMethod("RequiresVessel"));
            Assert.Equal(0, (int)KSP.UI.AlarmUIDisplayMode.Add);
        }
    }
}
