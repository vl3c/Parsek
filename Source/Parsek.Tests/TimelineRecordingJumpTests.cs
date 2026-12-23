using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Security;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Finding Timeline rows: a click on a flight in the Kerbals window scrolls to that flight's
    /// start row whatever the Timeline was filtered to, and a time preset keeps every row its
    /// hover names. The jump runs the production chain: end states, Flights row, ScrollToRecording,
    /// Timeline rows, the window's own visibility filter, the scroll-target search.
    /// </summary>
    [Collection("Sequential")]
    public class TimelineRecordingJumpTests : IDisposable
    {
        private const BindingFlags F = BindingFlags.NonPublic | BindingFlags.Instance;
        private static double Day => ParsekTimeFormat.SecsPerDay;
        private readonly List<string> logLines = new List<string>();
        private ParsekUI ui;
        private TimelineWindowUI timeline;

        public TimelineRecordingJumpTests()
        {
            RecordingStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekTimeFormat.KerbinTimeOverrideForTesting = true;
        }

        public void Dispose()
        {
            try { ui?.Cleanup(); }
            catch (SecurityException) { }
            catch (MissingMethodException) { }
            ParsekUI.ResetUiComplexityModeForTesting();
            RecordingStore.ResetForTesting();
            ParsekTimeFormat.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        // ------------------------------------------------------------------ the jump

        private static Recording Leg(string id, double start, double end,
            string chainId = null, int chainIndex = -1, KerbalEndState state = KerbalEndState.Recovered)
            => new Recording
            {
                RecordingId = id, VesselName = "Mun One", TreeId = "tree",
                ExplicitStartUT = start, ExplicitEndUT = end, ChainId = chainId, ChainIndex = chainIndex,
                CrewEndStates = new Dictionary<string, KerbalEndState> { { "Jebediah Kerman", state } },
                CrewEndStatesResolved = true
            };

        // One launch the optimizer cut at the atmosphere: ascent, then space and return.
        private static List<Recording> TwoLegFlight() => new List<Recording>
        {
            Leg("ascent", 100, 300, "c", 0, KerbalEndState.Aboard),
            Leg("return", 300, 900, "c", 1)
        };

        // Clicks the kerbal's one Flights row and returns the row the Timeline scrolls to, or null.
        private string Click(List<Recording> recs, Action<TimelineWindowUI> before = null)
        {
            ui = ParsekWindowSet.BuildUI(UIMode.KSC);
            timeline = ParsekWindowSet.Of(ui).GetTimelineUI();
            before?.Invoke(timeline);
            foreach (Recording rec in recs) RecordingStore.AddRecordingWithTreeForTesting(rec);

            KerbalsPresentation.FlightRow row = KerbalsPresentation.BuildFlightRows(
                KerbalsWindowUI.BuildEndStates(recs), null, null, null, null, null, ut => "date")
                .Single().Rows.Single();
            KerbalsWindowUI.OnFatesRowClicked(timeline.ScrollToRecording, row.RecordingId);

            List<TimelineEntry> rows = TimelineBuilder.Build(recs, new List<GameAction>(),
                new List<Milestone>(), _ => true);
            var target = (TimelineWindowUI.TimelineScrollTarget)typeof(TimelineWindowUI)
                .GetField("pendingScrollTarget", F).GetValue(timeline);
            MethodInfo visible = typeof(TimelineWindowUI).GetMethod("IsEntryVisible", F);
            int found = TimelineWindowUI.FindScrollTargetRow(rows,
                e => (bool)visible.Invoke(timeline, new object[] { e, 1000.0 }), target, 1000.0);
            return found >= 0 ? target.RecordingId : null;
        }

        [Fact]
        public void OneLegFlight_FindsItsLaunchRow()
            => Assert.Equal("only", Click(new List<Recording> { Leg("only", 100, 900) }));

        [Fact]
        public void TwoLegFlight_FindsTheLaunchRowOfItsFirstLeg()
        {
            Assert.Equal("ascent", Click(TwoLegFlight()));
            Assert.Contains(logLines, l => l.Contains("[Timeline]")
                && l.Contains("recordingId=return") && l.Contains("row=ascent, match=SameChain")
                && l.Contains("filtersOpened=none"));
        }

        [Fact]
        public void RecordingsToggleOff_IsTurnedOn()
        {
            Assert.Equal("ascent", Click(TwoLegFlight(), t => t.ShowRecordingEntriesForTesting = false));
            Assert.True(timeline.ShowRecordingEntriesForTesting);
        }

        [Fact]
        public void TimeRangeThatHidesTheRow_IsCleared()
        {
            Assert.Equal("ascent",
                Click(TwoLegFlight(), t => ui.TimeRangeFilter.SetRange(950, 1000, "Last Day")));
            Assert.False(ui.TimeRangeFilter.IsActive);
            Assert.Contains(logLines, l => l.Contains("filtersOpened=range:Last Day"));
        }

        [Fact]
        public void TimeRangeThatShowsTheRow_IsKept()
        {
            Assert.Equal("ascent",
                Click(TwoLegFlight(), t => ui.TimeRangeFilter.SetRange(50, 1000, "Last Day")));
            Assert.Equal("Last Day", ui.TimeRangeFilter.ActivePresetName);
        }

        [Theory]
        [InlineData((int)TimelineWindowUI.TimelineTierFilterMode.Details, false,
            (int)TimelineWindowUI.TimelineTierFilterMode.Details)]
        [InlineData((int)TimelineWindowUI.TimelineTierFilterMode.RewindOrFastForward, false,
            (int)TimelineWindowUI.TimelineTierFilterMode.Overview)]
        [InlineData((int)TimelineWindowUI.TimelineTierFilterMode.Milestones, false,
            (int)TimelineWindowUI.TimelineTierFilterMode.Overview)]
        [InlineData((int)TimelineWindowUI.TimelineTierFilterMode.Overview, true,
            (int)TimelineWindowUI.TimelineTierFilterMode.Details)]
        public void ViewForAStartRow_IsOneThatListsIt(int current, bool isEva, int expected)
            => Assert.Equal(expected, (int)TimelineWindowUI.ResolveViewForStartRow(
                (TimelineWindowUI.TimelineTierFilterMode)current, isEva));

        [Fact]
        public void EvaFlight_OpensDetails_TheOnlyViewWithEvaRows()
        {
            Recording eva = Leg("eva", 400, 500);
            eva.VesselName = "Jebediah Kerman";
            eva.EvaCrewName = "Jebediah Kerman";
            Assert.Equal("eva", Click(new List<Recording> { eva }));
            Assert.Equal((int)TimelineWindowUI.TimelineTierFilterMode.Details,
                timeline.TierFilterModeIndexForTesting);
        }

        [Fact]
        public void ArchivedFlight_HasNoRow_AndLeavesTheFiltersAlone()
        {
            List<Recording> recs = TwoLegFlight();
            foreach (Recording r in recs) r.Hidden = true;
            Assert.Null(Click(recs, t =>
            {
                t.TierFilterModeIndexForTesting = (int)TimelineWindowUI.TimelineTierFilterMode.Milestones;
                t.ShowRecordingEntriesForTesting = false;
            }));
            Assert.False(timeline.ShowRecordingEntriesForTesting);
            Assert.Equal((int)TimelineWindowUI.TimelineTierFilterMode.Milestones,
                timeline.TierFilterModeIndexForTesting);
        }

        [Fact]
        public void TreeChild_PrefersItsOwnLaunch_ThenTheNearestEarlierLaunch()
        {
            Recording station = Leg("station", 100, 5000);
            station.VesselPersistentId = 1;
            Recording ferry = Leg("ferry", 1000, 2000);
            ferry.VesselPersistentId = 2;
            Recording later = Leg("later", 4000, 5000);
            later.VesselPersistentId = 3;
            Recording undocked = Leg("undocked", 3000, 3500);
            undocked.ParentBranchPointId = "bp";
            var recs = new List<Recording> { station, ferry, later, undocked };

            undocked.VesselPersistentId = 1;
            Assert.Equal("station", TimelineRecordingJump.Resolve("undocked", recs, out var how).RecordingId);
            Assert.Equal(TimelineRecordingJump.Match.SameLaunch, how);

            undocked.VesselPersistentId = 9;
            Assert.Equal("ferry", TimelineRecordingJump.Resolve("undocked", recs, out how).RecordingId);
            Assert.Equal(TimelineRecordingJump.Match.SameTree, how);
        }

        [Fact]
        public void AnotherMission_IsNeverTheTarget()
        {
            Recording child = Leg("child", 300, 400);
            child.ParentBranchPointId = "bp";
            Recording other = Leg("other", 100, 200);
            other.TreeId = "other-tree";
            Assert.Null(TimelineRecordingJump.Resolve(
                "child", new List<Recording> { child, other }, out var how));
            Assert.Equal(TimelineRecordingJump.Match.None, how);
        }

        /// <summary>The rule the jump reads is the one the builder draws by.</summary>
        [Fact]
        public void HasStartRow_AgreesWithTheBuilder()
        {
            Recording plain = Leg("plain", 1, 2), chained = Leg("chained", 2, 3, "c", 1),
                child = Leg("child", 3, 4), eva = Leg("eva", 4, 5), hidden = Leg("hidden", 5, 6),
                debris = Leg("debris", 6, 7);
            child.ParentBranchPointId = "bp";
            eva.ParentBranchPointId = "bp";
            eva.EvaCrewName = "Jebediah Kerman";
            hidden.Hidden = true;
            debris.IsDebris = true;
            var recs = new List<Recording> { plain, chained, child, eva, hidden, debris };
            string[] drawn = TimelineBuilder.Build(recs, new List<GameAction>(), new List<Milestone>(), _ => true)
                .Where(e => e.Type == TimelineEntryType.RecordingStart).Select(e => e.RecordingId).ToArray();
            Assert.Equal(new[] { "plain", "eva" }, drawn);
            Assert.Equal(drawn, recs.Where(TimelineRecordingJump.HasStartRow).Select(r => r.RecordingId).ToArray());
        }

        // ------------------------------------------------------------------ the presets

        // The window's bounds as DrawTimeRangeFilterBar computes them at the last data change,
        // then the preset button's own click body.
        private static TimeRangeFilterState Press(string preset, List<Recording> recs,
            double boundsUT, double nowUT, out float thumbMin, out float thumbMax)
        {
            var window = new TimelineWindowUI(null);
            TimeRangeFilterLogic.ComputeSliderBounds(recs, boundsUT, out double min, out double max);
            typeof(TimelineWindowUI).GetField("sliderBoundMin", F).SetValue(window, (float)min);
            typeof(TimelineWindowUI).GetField("sliderBoundMax", F).SetValue(window, (float)max);
            var filter = new TimeRangeFilterState();
            window.ApplyTimeRangePreset(filter, preset, nowUT);
            thumbMin = (float)typeof(TimelineWindowUI).GetField("sliderMin", F).GetValue(window);
            thumbMax = (float)typeof(TimelineWindowUI).GetField("sliderMax", F).GetValue(window);
            return filter;
        }

        private static List<Recording> OneFlight() => new List<Recording>
        {
            new Recording { RecordingId = "r", VesselName = "V",
                ExplicitStartUT = 50 * Day, ExplicitEndUT = 51 * Day }
        };

        [Theory]
        [InlineData("Last 30d", false, 59)] // yesterday's tech unlock, no flight recorded yet
        [InlineData("Last 30d", true, 45)]  // before the first flight
        [InlineData("Last 30d", true, 50)]  // the flight itself
        [InlineData("This Year", true, 80)] // a committed action still ahead
        public void Preset_ShowsEveryRowItNames(string preset, bool withFlight, double rowDay)
        {
            TimeRangeFilterState f = Press(preset, withFlight ? OneFlight() : new List<Recording>(),
                60 * Day, 60 * Day, out _, out _);
            Assert.True(TimeRangeFilterLogic.IsUTInRange(rowDay * Day, f.MinUT, f.MaxUT));
        }

        [Theory]
        [InlineData("Last 30d", 29)]
        [InlineData("Last 30d", 61)]
        public void Preset_StillHidesTheRowsOutsideIt(string preset, double rowDay)
        {
            TimeRangeFilterState f = Press(preset, OneFlight(), 60 * Day, 60 * Day, out _, out _);
            Assert.False(TimeRangeFilterLogic.IsUTInRange(rowDay * Day, f.MinUT, f.MaxUT));
        }

        [Fact]
        public void Preset_KeepsTheThumbsOnTheSlider()
        {
            Press("This Year", OneFlight(), 60 * Day, 60 * Day, out float lo, out float hi);
            Assert.Equal((float)(50 * Day), lo);
            Assert.Equal((float)(60 * Day), hi);
        }

        // ------------------------------------------- the Custom sliders reach every row

        // One flight on day 50 to 51, now day 60, and Space Center rows around it.
        private static TimelineWindowUI WithRows(TimeRangeFilterState filter,
            List<Recording> recs, params double[] rowUTs)
        {
            var window = new TimelineWindowUI(null);
            window.RefreshSliderBounds(filter, recs,
                rowUTs.Select(ut => new TimelineEntry { UT = ut }).ToList(), 60 * Day);
            return window;
        }

        private static float Thumb(TimelineWindowUI window, string field)
            => (float)typeof(TimelineWindowUI).GetField(field, F).GetValue(window);

        [Fact]
        public void Custom_DraggingOnlyTo_KeepsTheRowsBeforeTheFirstFlight()
        {
            // 40000.0137 is a value whose float is ABOVE it: the bound itself must be stored.
            double early = 40000.0137;
            Assert.True((float)early > early);
            var filter = new TimeRangeFilterState();
            var window = WithRows(filter, OneFlight(), early, 50 * Day);
            window.ApplyTimeRangePreset(filter, "This Year", 60 * Day);
            window.SetCustomRangeSelected(filter, true);

            window.ApplyCustomSliderRange(filter, Thumb(window, "sliderMin"), (float)(55 * Day));

            Assert.True(TimeRangeFilterLogic.IsUTInRange(early, filter.MinUT, filter.MaxUT));
        }

        [Fact]
        public void Custom_DraggingOnlyFrom_KeepsTheRowsAfterNow()
        {
            double late = 80 * Day; // a committed action still ahead
            var filter = new TimeRangeFilterState();
            var window = WithRows(filter, OneFlight(), 50 * Day, late);
            window.ApplyTimeRangePreset(filter, "This Year", 60 * Day);
            window.SetCustomRangeSelected(filter, true);

            window.ApplyCustomSliderRange(filter, (float)(45 * Day), Thumb(window, "sliderMax"));

            Assert.True(TimeRangeFilterLogic.IsUTInRange(late, filter.MinUT, filter.MaxUT));
        }

        [Fact]
        public void Custom_ACareerWithNoFlight_HasARangeToSlideOver()
        {
            var window = WithRows(null, new List<Recording>(), 5 * Day, double.NaN, 9 * Day);
            Assert.Equal((float)(5 * Day), Thumb(window, "sliderMin"));
            Assert.Equal((float)(60 * Day), Thumb(window, "sliderMax"));
        }

        [Fact]
        public void NewRows_MoveTheThumbsToTheEnds_OnlyWithNoRangeInForce()
        {
            var filter = new TimeRangeFilterState();
            var window = WithRows(filter, OneFlight());
            Assert.Equal((float)(50 * Day), Thumb(window, "sliderMin"));
            var rows = new List<TimelineEntry> { new TimelineEntry { UT = 2 * Day } };
            window.RefreshSliderBounds(filter, OneFlight(), rows, 60 * Day);
            Assert.Equal((float)(2 * Day), Thumb(window, "sliderMin"));

            window.ApplyCustomSliderRange(filter, (float)(52 * Day), (float)(55 * Day));
            window.RefreshSliderBounds(filter, OneFlight(), rows, 61 * Day);
            Assert.Equal((float)(52 * Day), Thumb(window, "sliderMin"));
            Assert.Equal((float)(55 * Day), Thumb(window, "sliderMax"));
        }
    }
}
