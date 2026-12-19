using System;
using System.Collections.Generic;
using Parsek;
using Parsek.Logistics;
using Parsek.Tests.Generators;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// M2 Phase 3 (plan D4/D5): harvest-window lifecycle. Pins the
    /// threshold-crossing open/close decision, the open-at-start /
    /// close-at-stop flags, the rails-entry re-baseline rule, the false-alarm
    /// reopen unwind (#287 precedent), and the positive-delta harvested
    /// manifest with the D2 direction-sensitive name filter.
    /// </summary>
    [Collection("Sequential")]
    public class RouteHarvestCaptureTests : System.IDisposable
    {
        public RouteHarvestCaptureTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            ResourceTransferability.ResetForTesting();
        }

        public void Dispose()
        {
            ResourceTransferability.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static Dictionary<string, ResourceAmount> Res(
            params (string name, double amount)[] entries)
        {
            var dict = new Dictionary<string, ResourceAmount>();
            foreach (var (name, amount) in entries)
                dict[name] = new ResourceAmount { amount = amount, maxAmount = 10000.0 };
            return dict;
        }

        private static RouteHarvestWindow OpenTestWindow(
            double ut = 1000.0,
            Dictionary<string, ResourceAmount> startManifest = null,
            bool atRecordingStart = false)
        {
            return RouteHarvestCapture.OpenWindow(
                ut,
                startManifest ?? Res(("Ore", 0.0)),
                "Minmus", -0.55, 78.25, 2412.5,
                (int)Vessel.Situations.LANDED,
                new List<string> { "100:ModuleResourceHarvester:Drill-O-Matic" },
                atRecordingStart);
        }

        // ---------- Threshold-crossing decision ----------

        [Theory]
        [InlineData(true, false, (int)HarvestActivityTransition.Open)]
        [InlineData(false, true, (int)HarvestActivityTransition.Close)]
        [InlineData(true, true, (int)HarvestActivityTransition.None)]
        [InlineData(false, false, (int)HarvestActivityTransition.None)]
        public void EvaluateTransition_Matrix(bool anyActive, bool windowOpen, int expected)
        {
            Assert.Equal((HarvestActivityTransition)expected,
                RouteHarvestCapture.EvaluateTransition(anyActive, windowOpen));
        }

        // ---------- Rails gate for the poll (plan D4) ----------

        // catches: the harvest poll opening/closing a window off a PACKED
        // frame's manifest. OnPhysicsFrame's isOnRails gate does NOT cover a
        // surface-situation vessel (OnVesselGoOnRails early-returns for
        // LANDED/SPLASHED/PRELAUNCH BEFORE setting isOnRails), so the vessel's
        // own packed flag is the gate.
        [Theory]
        [InlineData(false, true)]   // off-rails, capturing: run
        [InlineData(true, false)]   // packed: never run
        public void ShouldRunHarvestPoll_Matrix(bool vesselPacked, bool expected)
        {
            Assert.Equal(expected, RouteHarvestCapture.ShouldRunHarvestPoll(vesselPacked));
        }

        // ---------- Rails-exit funnel consume (plan D4 warp rule) ----------

        // catches: a no-transition poll burning the rails-exit label, so the
        // close the warp-period toggle earned is attributed trigger=toggle. The
        // flag may only be consumed by a poll that actually emits a transition.
        [Theory]
        [InlineData((int)HarvestActivityTransition.None, false)]
        [InlineData((int)HarvestActivityTransition.Open, true)]
        [InlineData((int)HarvestActivityTransition.Close, true)]
        public void ShouldConsumeRailsExitFunnel_OnlyOnEmittedTransition(int transition, bool expected)
        {
            Assert.Equal(expected,
                RouteHarvestCapture.ShouldConsumeRailsExitFunnel((HarvestActivityTransition)transition));
        }

        // catches: the exact H38 shape - a landed drill rig warps with its
        // window open, the converter is toggled OFF while packed, and the first
        // off-rails poll must still see the funnel armed. Steady-state polls
        // between the exit and the close decide None, and None must not consume.
        [Fact]
        public void RailsExitFunnel_SurvivesSteadyStatePollsUntilTheClose()
        {
            bool railsExitPending = true;

            // Steady-state polls after the exit: converter still reads active
            // for a frame or two, window open -> None, flag must survive.
            for (int i = 0; i < 3; i++)
            {
                HarvestActivityTransition steady = RouteHarvestCapture.EvaluateTransition(
                    anyConverterActive: true, windowOpen: true);
                if (RouteHarvestCapture.ShouldConsumeRailsExitFunnel(steady))
                    railsExitPending = false;
            }
            Assert.True(railsExitPending, "A None poll must not consume the rails-exit funnel flag");

            // The close finally lands and takes the boundary label.
            HardCloseAssert(ref railsExitPending);
        }

        private static void HardCloseAssert(ref bool railsExitPending)
        {
            HarvestActivityTransition close = RouteHarvestCapture.EvaluateTransition(
                anyConverterActive: false, windowOpen: true);
            Assert.Equal(HarvestActivityTransition.Close, close);
            Assert.True(RouteHarvestCapture.ShouldConsumeRailsExitFunnel(close));

            string trigger = railsExitPending ? "rails-exit" : "toggle";
            railsExitPending = false;
            Assert.Equal("rails-exit", trigger);
        }

        // ---------- Rails-exit label validity window (plan D4 warp rule) ----------

        // catches: the funnel flag surviving no-transition polls FOREVER, so a player
        // toggle minutes after a warp exit is labelled trigger=rails-exit - asserting a
        // causal link to a boundary it has nothing to do with. The flag must still be
        // armed AND the transition must land near the boundary. The two "true" ages at
        // the top are the MEASURED H38 shape (run 2026-08-28_1858: rails exit at UT
        // 27.64, close at 27.66; entry-side arm at 27.24), so the WarpToggle cell's
        // pinned trigger=rails-exit token is unaffected by this bound.
        [Theory]
        [InlineData(true, 1000.0, 1000.02, true)]   // measured: close 0.02s after the exit
        [InlineData(true, 1000.0, 1000.42, true)]   // measured: the entry-side arm's age
        [InlineData(true, 1000.0, 1005.0, true)]    // exactly at the bound
        [InlineData(true, 1000.0, 1005.01, false)]  // just past it -> a player toggle
        [InlineData(true, 1000.0, 1600.0, false)]   // ten minutes later
        [InlineData(false, 1000.0, 1000.02, false)] // nothing armed
        [InlineData(true, 1000.0, 999.0, false)]    // clock ran backwards (quickload / rewind)
        public void IsRailsExitLabelStillValid_BoundedToTheBoundary(
            bool pending, double armedUT, double nowUT, bool expected)
        {
            Assert.Equal(expected,
                RouteHarvestCapture.IsRailsExitLabelStillValid(pending, armedUT, nowUT));
        }

        // An arm that never stamped a UT cannot claim the boundary label.
        [Fact]
        public void IsRailsExitLabelStillValid_UnstampedArmIsInvalid()
        {
            Assert.False(RouteHarvestCapture.IsRailsExitLabelStillValid(true, double.NaN, 1000.0));
            Assert.False(RouteHarvestCapture.IsRailsExitLabelStillValid(true, 1000.0, double.NaN));
        }

        // ---------- Rails-entry re-baseline (plan D4 warp rule) ----------

        // catches: warp-period production going unwitnessed when activation
        // raced the poll - converters active with no window open at rails
        // entry must open one AT the boundary.
        [Fact]
        public void RailsEntry_ConvertersActiveNoWindow_Opens()
        {
            Assert.True(RouteHarvestCapture.ShouldOpenWindowAtRailsEntry(
                anyConverterActive: true, windowOpen: false));
        }

        // catches: a rails entry disturbing an already-open window (production
        // continues inside it - correct, no action).
        [Fact]
        public void RailsEntry_WindowAlreadyOpen_NoAction()
        {
            Assert.False(RouteHarvestCapture.ShouldOpenWindowAtRailsEntry(
                anyConverterActive: true, windowOpen: true));
        }

        [Fact]
        public void RailsEntry_NoConvertersActive_NoAction()
        {
            Assert.False(RouteHarvestCapture.ShouldOpenWindowAtRailsEntry(
                anyConverterActive: false, windowOpen: false));
        }

        // ---------- Open / close mechanics ----------

        [Fact]
        public void OpenWindow_PopulatesSpanLocationAndFlags()
        {
            RouteHarvestWindow window = OpenTestWindow(ut: 1234.5, atRecordingStart: true);

            Assert.Equal(1234.5, window.StartUT);
            Assert.True(window.IsOpen);
            Assert.True(double.IsNaN(window.EndUT));
            Assert.True(window.OpenedAtRecordingStart);
            Assert.False(window.ClosedAtRecordingStop);
            Assert.Equal(0.0, window.StartTransportResources["Ore"].amount);
            Assert.Null(window.EndTransportResources);
            Assert.Equal("Minmus", window.BodyName);
            // The name says LOCATION, so the three coordinates are pinned too: they feed
            // the M2 Phase 5 harvest-origin endpoint, and swapping the latitude and
            // longitude assignments left every other assertion here green.
            Assert.Equal(-0.55, window.Latitude);
            Assert.Equal(78.25, window.Longitude);
            Assert.Equal(2412.5, window.Altitude);
            Assert.Equal((int)Vessel.Situations.LANDED, window.SituationAtOpen);
            Assert.Single(window.ActiveConverters);
            Assert.StartsWith("harvest-", window.WindowId);
        }

        [Fact]
        public void CloseWindow_SetsEndSpanManifestAndStopFlag()
        {
            RouteHarvestWindow window = OpenTestWindow();

            RouteHarvestCapture.CloseWindow(window, 2000.0, Res(("Ore", 120.0)), atRecordingStop: true);

            Assert.False(window.IsOpen);
            Assert.Equal(2000.0, window.EndUT);
            Assert.True(window.ClosedAtRecordingStop);
            Assert.Equal(120.0, window.EndTransportResources["Ore"].amount);
        }

        // ---------- D4 stop/false-alarm rule (the #287 unwind precedent) ----------

        // catches: a chain-boundary stop abandoned by ResumeAfterFalseAlarm
        // leaving the window closed - post-resume drilling would land outside
        // any window and the gain check would reject it as unaccounted.
        [Fact]
        public void FalseAlarmResume_ReopensWindowClosedByAbandonedStop()
        {
            RouteHarvestWindow window = OpenTestWindow(ut: 1000.0);
            RouteHarvestCapture.CloseWindow(window, 1500.0, Res(("Ore", 60.0)), atRecordingStop: true);
            Assert.False(window.IsOpen);

            RouteHarvestCapture.ReopenWindow(window);

            Assert.True(window.IsOpen);
            Assert.True(double.IsNaN(window.EndUT));
            Assert.False(window.ClosedAtRecordingStop);
            Assert.Null(window.EndTransportResources);
            // The original open-time baseline survives the unwind: the window
            // keeps accounting from its true start.
            Assert.Equal(1000.0, window.StartUT);
            Assert.Equal(0.0, window.StartTransportResources["Ore"].amount);

            // The eventual REAL stop closes it again cleanly.
            RouteHarvestCapture.CloseWindow(window, 2500.0, Res(("Ore", 200.0)), atRecordingStop: true);
            Assert.Equal(2500.0, window.EndUT);
            Assert.Equal(200.0, window.EndTransportResources["Ore"].amount);
        }

        // ---------- Harvested manifest (positive deltas, D2 names) ----------

        [Fact]
        public void ComputeWindowHarvestedManifest_PositiveDeltasOnly()
        {
            ResourceTransferability.DefinitionLookupOverrideForTesting = _ => true;
            RouteHarvestWindow window = OpenTestWindow(
                startManifest: Res(("Ore", 10.0), ("LiquidFuel", 500.0)));
            RouteHarvestCapture.CloseWindow(window, 2000.0,
                Res(("Ore", 130.0), ("LiquidFuel", 450.0)), atRecordingStop: false);

            Dictionary<string, double> harvested =
                RouteHarvestCapture.ComputeWindowHarvestedManifest(window);

            Assert.Single(harvested);
            Assert.Equal(120.0, harvested["Ore"]);
            // The LiquidFuel LOSS (drill power generation etc.) is not a
            // harvest - losses are outside M2's checked surface.
            Assert.False(harvested.ContainsKey("LiquidFuel"));
        }

        // catches: an activated-but-stalled drill (no ground contact, no
        // asteroid) producing a phantom gain - zero delta nets an empty
        // harvested manifest, harmlessly.
        [Fact]
        public void ComputeWindowHarvestedManifest_StalledDrill_NetsZero()
        {
            ResourceTransferability.DefinitionLookupOverrideForTesting = _ => true;
            RouteHarvestWindow window = OpenTestWindow(startManifest: Res(("Ore", 10.0)));
            RouteHarvestCapture.CloseWindow(window, 2000.0, Res(("Ore", 10.0)), atRecordingStop: false);

            Assert.Empty(RouteHarvestCapture.ComputeWindowHarvestedManifest(window));
        }

        // catches (D2 direction pin): always-ignored or undefined names
        // entering the ADMISSION-direction harvested manifest. An
        // undefined-name positive gain stays visible to the Phase 4 gain
        // check (which reads the raw window manifests) and counts as
        // UNACCOUNTED there - it must never be admitted as harvested.
        [Fact]
        public void ComputeWindowHarvestedManifest_ExcludesECAndUndefined()
        {
            ResourceTransferability.DefinitionLookupOverrideForTesting =
                name => name != CrpFixtures.UninstalledModResource;
            RouteHarvestWindow window = OpenTestWindow(startManifest: Res(
                ("Ore", 0.0),
                ("ElectricCharge", 10.0),
                (CrpFixtures.UninstalledModResource, 0.0)));
            RouteHarvestCapture.CloseWindow(window, 2000.0, Res(
                ("Ore", 50.0),
                ("ElectricCharge", 100.0),
                (CrpFixtures.UninstalledModResource, 25.0)), atRecordingStop: false);

            Dictionary<string, double> harvested =
                RouteHarvestCapture.ComputeWindowHarvestedManifest(window);

            Assert.Single(harvested);
            Assert.Equal(50.0, harvested["Ore"]);
        }

        [Fact]
        public void ComputeWindowHarvestedManifest_OpenWindow_Empty()
        {
            RouteHarvestWindow window = OpenTestWindow();

            Assert.Empty(RouteHarvestCapture.ComputeWindowHarvestedManifest(window));
        }

        // catches: a resource that first appears in the END manifest (empty
        // tank pruned from start, or tank added by EVA construction) being
        // missed - absent start counts as 0.
        [Fact]
        public void ComputeWindowHarvestedManifest_ResourceAbsentAtStart_FullEndAmountCounts()
        {
            ResourceTransferability.DefinitionLookupOverrideForTesting = _ => true;
            RouteHarvestWindow window = OpenTestWindow(startManifest: null);
            window.StartTransportResources = null;
            RouteHarvestCapture.CloseWindow(window, 2000.0, Res(("Ore", 42.0)), atRecordingStop: false);

            Assert.Equal(42.0, RouteHarvestCapture.ComputeWindowHarvestedManifest(window)["Ore"]);
        }

        // ---------- D14 forwarding + clone sites ----------

        // catches (D14): the tree-mode stop flush dropping the leg's windows.
        // The capture carries the full recorder-side list; the flush adopts it
        // wholesale per active stop.
        [Fact]
        public void TreeModeStop_ForwardsHarvestWindows()
        {
            var target = new Recording { RecordingId = "tree-rec" };
            var capture = new Recording { RecordingId = "capture" };
            RouteHarvestWindow window = OpenTestWindow();
            RouteHarvestCapture.CloseWindow(window, 2000.0, Res(("Ore", 120.0)), atRecordingStop: true);
            capture.RouteHarvestWindows = new List<RouteHarvestWindow> { window };

            bool changed = ParsekFlight.ApplyCapturedLogisticsMetadataToRecording(
                target, capture, "test");

            Assert.True(changed);
            Assert.NotNull(target.RouteHarvestWindows);
            Assert.Single(target.RouteHarvestWindows);
            Assert.NotSame(window, target.RouteHarvestWindows[0]);
            Assert.Equal(120.0, target.RouteHarvestWindows[0].EndTransportResources["Ore"].amount);
        }

        private static RouteHarvestWindow ClosedTestWindow(double openUT, double closeUT, double ore)
        {
            RouteHarvestWindow window = OpenTestWindow(ut: openUT);
            RouteHarvestCapture.CloseWindow(window, closeUT, Res(("Ore", ore)), atRecordingStop: true);
            return window;
        }

        // catches (todo ROUTES-FINISH-1-0-6 D3): a recorder that RESUMES a recording
        // (promotion from the background, a committed-tree or quickload resume) starts
        // with an empty window list (FlightRecorder.InitializeRecordingFlags), so its
        // stop capture carries only the windows IT recorded. Replacing the row's list
        // with the capture's lost the windows an earlier recorder flushed onto the row,
        // and the route analysis then read that mining as an untracked cargo gain.
        [Fact]
        public void ResumedRecorderStop_KeepsWindowsAnEarlierRecorderFlushed()
        {
            var logLines = new List<string>();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            var target = new Recording
            {
                RecordingId = "tree-rec",
                RouteHarvestWindows = new List<RouteHarvestWindow>
                    { ClosedTestWindow(1000.0, 2000.0, 120.0) }
            };
            var capture = new Recording
            {
                RecordingId = "capture",
                RouteHarvestWindows = new List<RouteHarvestWindow>
                    { ClosedTestWindow(3000.0, 4000.0, 80.0) }
            };

            bool changed = ParsekFlight.ApplyCapturedLogisticsMetadataToRecording(
                target, capture, "test");

            Assert.True(changed);
            Assert.Equal(2, target.RouteHarvestWindows.Count);
            Assert.Equal(1000.0, target.RouteHarvestWindows[0].StartUT);
            Assert.Equal(120.0, target.RouteHarvestWindows[0].EndTransportResources["Ore"].amount);
            Assert.Equal(3000.0, target.RouteHarvestWindows[1].StartUT);
            Assert.NotSame(capture.RouteHarvestWindows[0], target.RouteHarvestWindows[1]);
            Assert.Contains(logLines, l => l.Contains("[Flight]")
                && l.Contains("harvest windows merged")
                && l.Contains("kept=1") && l.Contains("replaced=0") && l.Contains("added=1")
                && l.Contains("total=2"));
        }

        // catches (todo ROUTES-FINISH-1-0-6 T4.5, follow-up of PR #3318): the quickload
        // trim cutting every trajectory list but not the harvest windows, so mining from
        // the future the load abandoned stayed on the row and, now that a resumed
        // recorder's stop merges into the row instead of replacing it, was credited to
        // the route next to what the resumed flight mines. A window whose end was measured
        // after the cutoff (still open, or closed past it) goes too: its end manifest is
        // the abandoned future's, and it is never clipped.
        [Fact]
        public void QuickloadTrim_DropsHarvestWindowsPastTheCutoff()
        {
            var logLines = new List<string>();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            RouteHarvestWindow before = ClosedTestWindow(1000.0, 2000.0, 120.0);
            RouteHarvestWindow endsAtCutoff = ClosedTestWindow(2100.0, 2500.0, 150.0);
            var rec = new Recording
            {
                RecordingId = "quickload-rec",
                RouteHarvestWindows = new List<RouteHarvestWindow>
                {
                    before,
                    endsAtCutoff,
                    ClosedTestWindow(2400.0, 2700.0, 160.0),
                    ClosedTestWindow(3000.0, 4000.0, 80.0),
                    OpenTestWindow(ut: 2450.0)
                }
            };

            Assert.True(ParsekScenario.TrimRecordingPastUT(rec, 2500.0));

            Assert.Equal(new[] { before, endsAtCutoff }, rec.RouteHarvestWindows);
            Assert.Contains(logLines, l => l.Contains("[Scenario]") && l.Contains("harvest windows trimmed")
                && l.Contains("dropped=3") && l.Contains("straddling=2") && l.Contains("kept=2"));

            // Nothing past the cutoff: no change, no line.
            logLines.Clear();
            var quiet = new Recording { RecordingId = "quiet", RouteHarvestWindows = new List<RouteHarvestWindow> { before } };
            Assert.False(ParsekScenario.TrimHarvestWindowsPastUT(quiet, 2500.0));
            Assert.Equal(new[] { before }, quiet.RouteHarvestWindows);
            Assert.DoesNotContain(logLines, l => l.Contains("harvest windows trimmed"));
        }

        // catches: a resumed recorder that mined nothing wiping the row's windows, or
        // logging a merge that did not happen.
        [Fact]
        public void ResumedRecorderStop_NoNewWindows_KeepsTheRowsWindows()
        {
            var logLines = new List<string>();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            RouteHarvestWindow kept = ClosedTestWindow(1000.0, 2000.0, 120.0);
            var target = new Recording
            {
                RecordingId = "tree-rec",
                RouteHarvestWindows = new List<RouteHarvestWindow> { kept }
            };

            ParsekFlight.ApplyCapturedLogisticsMetadataToRecording(
                target, new Recording { RecordingId = "capture" }, "test");
            ParsekFlight.ApplyCapturedLogisticsMetadataToRecording(
                target,
                new Recording
                {
                    RecordingId = "capture-empty",
                    RouteHarvestWindows = new List<RouteHarvestWindow>()
                },
                "test");

            Assert.Single(target.RouteHarvestWindows);
            Assert.Same(kept, target.RouteHarvestWindows[0]);
            Assert.DoesNotContain(logLines, l => l.Contains("harvest windows merged"));
        }

        // catches: the same window captured again (a stop the recorder resumed from as a
        // false alarm forwards its whole list once more, with the reopened window closed
        // later) being duplicated instead of updated in place, or the order changing.
        [Fact]
        public void RecapturedWindow_ReplacedInPlace_NotDuplicated()
        {
            var logLines = new List<string>();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            RouteHarvestWindow first = ClosedTestWindow(1000.0, 2000.0, 120.0);
            RouteHarvestWindow second = ClosedTestWindow(3000.0, 4000.0, 80.0);
            var target = new Recording
            {
                RecordingId = "tree-rec",
                RouteHarvestWindows = RouteProofMetadata.CloneHarvestWindows(
                    new List<RouteHarvestWindow> { first, second })
            };
            RouteHarvestWindow secondLater = ClosedTestWindow(3000.0, 5000.0, 95.0);
            RouteHarvestWindow third = ClosedTestWindow(6000.0, 7000.0, 10.0);
            var capture = new Recording
            {
                RecordingId = "capture",
                RouteHarvestWindows = new List<RouteHarvestWindow> { first, secondLater, third }
            };

            ParsekFlight.ApplyCapturedLogisticsMetadataToRecording(target, capture, "test");

            Assert.Equal(3, target.RouteHarvestWindows.Count);
            Assert.Equal(first.WindowId, target.RouteHarvestWindows[0].WindowId);
            Assert.Equal(secondLater.WindowId, target.RouteHarvestWindows[1].WindowId);
            Assert.Equal(5000.0, target.RouteHarvestWindows[1].EndUT);
            Assert.Equal(95.0, target.RouteHarvestWindows[1].EndTransportResources["Ore"].amount);
            Assert.Equal(third.WindowId, target.RouteHarvestWindows[2].WindowId);
            Assert.Contains(logLines, l => l.Contains("harvest windows merged")
                && l.Contains("kept=0") && l.Contains("replaced=2") && l.Contains("added=1")
                && l.Contains("total=3"));
        }

        [Fact]
        public void RecordingCloneSites_CarryHarvestWindows()
        {
            var source = new Recording
            {
                RecordingId = "src",
                RouteHarvestWindows = new List<RouteHarvestWindow> { OpenTestWindow() }
            };

            Recording deepClone = Recording.DeepClone(source);
            Assert.NotNull(deepClone.RouteHarvestWindows);
            Assert.Single(deepClone.RouteHarvestWindows);
            Assert.NotSame(source.RouteHarvestWindows[0], deepClone.RouteHarvestWindows[0]);

            var artifactTarget = new Recording { RecordingId = "dst" };
            artifactTarget.ApplyPersistenceArtifactsFrom(source);
            Assert.NotNull(artifactTarget.RouteHarvestWindows);
            Assert.Single(artifactTarget.RouteHarvestWindows);

            // Null stays null (codec/hasher null-preservation contract).
            Recording nullClone = Recording.DeepClone(new Recording { RecordingId = "empty" });
            Assert.Null(nullClone.RouteHarvestWindows);
        }

        // ---------- Clone independence ----------

        [Fact]
        public void DeepClone_IsIndependent()
        {
            RouteHarvestWindow window = OpenTestWindow();
            RouteHarvestCapture.CloseWindow(window, 2000.0, Res(("Ore", 120.0)), atRecordingStop: true);

            RouteHarvestWindow clone = window.DeepClone();
            window.EndTransportResources["Ore"] = new ResourceAmount { amount = 1.0, maxAmount = 1.0 };
            window.ActiveConverters.Add("mutated");

            Assert.Equal(120.0, clone.EndTransportResources["Ore"].amount);
            Assert.Single(clone.ActiveConverters);
            Assert.Equal(window.WindowId, clone.WindowId);
            Assert.True(clone.ClosedAtRecordingStop);
        }

        // ---------- Free-inputs cheat mark (CHEAT-INFINITE-PROPELLANT-SUPPLY-ROUTE) ----------

        [Theory]
        [InlineData(true, false, true, false, true)]
        [InlineData(true, false, false, true, true)]
        [InlineData(true, false, true, true, true)]
        [InlineData(true, false, false, false, false)]
        [InlineData(false, false, true, true, false)]
        [InlineData(true, true, true, true, false)]
        public void ShouldMarkFreeInputsCheat_Matrix(
            bool windowOpen, bool alreadyMarked, bool infProp, bool infElec, bool expected)
        {
            Assert.Equal(expected,
                RouteHarvestCapture.ShouldMarkFreeInputsCheat(windowOpen, alreadyMarked, infProp, infElec));
        }

        [Fact]
        public void FreeInputsCheat_SurvivesDeepCloneAndTheCodec_AndIsSparse()
        {
            RouteHarvestWindow window = OpenTestWindow();
            RouteHarvestCapture.CloseWindow(window, 2000.0, Res(("Ore", 120.0)), atRecordingStop: false);
            window.FreeInputsCheat = true;
            Assert.True(window.DeepClone().FreeInputsCheat);

            var rec = new Recording { RecordingId = "cheat", RouteHarvestWindows = new List<RouteHarvestWindow> { window } };
            var node = new ConfigNode("RECORDING");
            RouteProofCodec.SerializeRouteProofMetadata(node, rec);
            var restored = new Recording();
            RouteProofCodec.DeserializeRouteProofMetadata(node, restored);
            Assert.True(restored.RouteHarvestWindows[0].FreeInputsCheat);

            // An honest window writes no key, so every older proof stays byte-identical.
            window.FreeInputsCheat = false;
            var plain = new ConfigNode("RECORDING");
            RouteProofCodec.SerializeRouteProofMetadata(plain, rec);
            Assert.DoesNotContain("freeInputsCheat", plain.ToString());
            var restoredPlain = new Recording();
            RouteProofCodec.DeserializeRouteProofMetadata(plain, restoredPlain);
            Assert.False(restoredPlain.RouteHarvestWindows[0].FreeInputsCheat);
        }

        [Fact]
        public void FreeInputsCheat_RecorderMarksTheOpenWindowAtEveryWindowEvent()
        {
            string src = FarWatchSource.Strip(FarWatchSource.Read("Recording", "FlightRecorder.cs"));
            string mark = "MarkOpenHarvestWindowIfFreeInputsCheat(";
            // Before the packed gate, so a cheat switched on during warp still marks the
            // window the unpack catch-up lands in.
            string poll = FarWatchSource.Body(src, "private void PollHarvestActivity(Vessel v)");
            int markAt = poll.IndexOf(mark, StringComparison.Ordinal);
            int packedAt = poll.IndexOf("ShouldRunHarvestPoll", StringComparison.Ordinal);
            Assert.True(markAt >= 0 && markAt < packedAt, "poll marks before the packed gate");
            foreach (string sig in new[]
            {
                "private void OpenHarvestWindow(",
                "private void CloseHarvestWindow(",
                "private void HandleHarvestRailsEntry(",
                "private void CloseHarvestWindowsAtStopAndForward(",
            })
                Assert.Contains(mark, FarWatchSource.Body(src, sig));
            string marker = FarWatchSource.Body(src, "private void MarkOpenHarvestWindowIfFreeInputsCheat(");
            Assert.Contains("RouteHarvestCapture.ShouldMarkFreeInputsCheat(", marker);
            string reader = FarWatchSource.Body(src, "private static void ReadFreeInputsCheats(");
            Assert.Contains("CheatOptions.InfinitePropellant", reader);
            Assert.Contains("CheatOptions.InfiniteElectricity", reader);
        }

        [Fact]
        public void FreeInputsCheat_IsNotHashed()
        {
            RouteHarvestWindow window = OpenTestWindow();
            RouteHarvestCapture.CloseWindow(window, 2000.0, Res(("Ore", 120.0)), atRecordingStop: false);
            var rec = new Recording { RecordingId = "h", RouteHarvestWindows = new List<RouteHarvestWindow> { window } };
            string before = RouteProofHasher.ComputeRouteProofHashFromRecording(rec);
            window.FreeInputsCheat = true;
            Assert.Equal(before, RouteProofHasher.ComputeRouteProofHashFromRecording(rec));
        }

        // ---------- Converted-input names ("Charge the converted input") ----------

        // catches (review of T4.1a): a fuel cell (LiquidFuel + Oxidizer into
        // ElectricCharge) counted as a converter whose input became route cargo.
        // Only converters with a routable output, or with no declared output, name
        // their inputs.
        [Fact]
        public void AddConverterInputNames_OnlyConvertersWithARoutableOutput()
        {
            var names = new List<string>();
            // fuel cell
            Assert.False(RouteHarvestCapture.AddConverterInputNames(names,
                new[] { "LiquidFuel", "Oxidizer" }, new[] { "ElectricCharge" }));
            Assert.Empty(names);
            // surface drill
            Assert.True(RouteHarvestCapture.AddConverterInputNames(names,
                new[] { "ElectricCharge" }, new[] { "Ore" }));
            // ISRU
            Assert.True(RouteHarvestCapture.AddConverterInputNames(names,
                new[] { "Ore", "ElectricCharge" }, new[] { "LiquidFuel", "Oxidizer" }));
            // no declared output (an asteroid drill, a modded module)
            Assert.True(RouteHarvestCapture.AddConverterInputNames(names,
                new[] { "ElectricCharge", "MonoPropellant" }, new string[0]));
            // non-routable output only
            Assert.False(RouteHarvestCapture.AddConverterInputNames(names,
                new[] { "XenonGas" }, new[] { "IntakeAir" }));
            Assert.Equal(new List<string> { "ElectricCharge", "MonoPropellant", "Ore" }, names);
        }

        [Fact]
        public void MergeConverterInputs_UnionsAndANullSideAddsNothing()
        {
            Assert.Null(RouteHarvestCapture.MergeConverterInputs(null, null));
            Assert.Equal(new List<string> { "Ore" },
                RouteHarvestCapture.MergeConverterInputs(null, new List<string> { "Ore" }));
            Assert.Empty(RouteHarvestCapture.MergeConverterInputs(new List<string>(), null));
            Assert.Equal(new List<string> { "ElectricCharge", "Ore" },
                RouteHarvestCapture.MergeConverterInputs(
                    new List<string> { "Ore", "ElectricCharge" }, new List<string> { "Ore" }));
        }

        // catches: the input list lost on save, or an empty list (only fuel cells
        // aboard: nothing to charge) read back as unknown. Absent stays null (a
        // window recorded before the list existed) and adds no node.
        [Fact]
        public void ConverterInputs_SurvivesDeepCloneAndTheCodec_AbsentStaysNull_NotHashed()
        {
            RouteHarvestWindow window = OpenTestWindow();
            RouteHarvestCapture.CloseWindow(window, 2000.0, Res(("Ore", 120.0)), atRecordingStop: false);
            var rec = new Recording { RecordingId = "inputs", RouteHarvestWindows = new List<RouteHarvestWindow> { window } };
            string hashWithout = RouteProofHasher.ComputeRouteProofHashFromRecording(rec);

            var legacy = new ConfigNode("RECORDING");
            RouteProofCodec.SerializeRouteProofMetadata(legacy, rec);
            Assert.DoesNotContain("CONVERTER_INPUTS", legacy.ToString());
            var restoredLegacy = new Recording();
            RouteProofCodec.DeserializeRouteProofMetadata(legacy, restoredLegacy);
            Assert.Null(restoredLegacy.RouteHarvestWindows[0].ConverterInputs);

            window.ConverterInputs = new List<string> { "Ore", "ElectricCharge" };
            Assert.Equal(window.ConverterInputs, window.DeepClone().ConverterInputs);
            Assert.NotSame(window.ConverterInputs, window.DeepClone().ConverterInputs);
            Assert.Equal(hashWithout, RouteProofHasher.ComputeRouteProofHashFromRecording(rec));
            var node = new ConfigNode("RECORDING");
            RouteProofCodec.SerializeRouteProofMetadata(node, rec);
            var restored = new Recording();
            RouteProofCodec.DeserializeRouteProofMetadata(node, restored);
            Assert.Equal(new List<string> { "ElectricCharge", "Ore" }, restored.RouteHarvestWindows[0].ConverterInputs);

            window.ConverterInputs = new List<string>();
            var empty = new ConfigNode("RECORDING");
            RouteProofCodec.SerializeRouteProofMetadata(empty, rec);
            var restoredEmpty = new Recording();
            RouteProofCodec.DeserializeRouteProofMetadata(empty, restoredEmpty);
            Assert.NotNull(restoredEmpty.RouteHarvestWindows[0].ConverterInputs);
            Assert.Empty(restoredEmpty.RouteHarvestWindows[0].ConverterInputs);
        }

        // The recorder samples the input list where it samples the plausible rates.
        [Fact]
        public void ConverterInputs_RecorderSamplesAtOpenCloseAndPartCountChange()
        {
            string src = FarWatchSource.Strip(FarWatchSource.Read("Recording", "FlightRecorder.cs"));
            foreach (string sig in new[]
            {
                "private void OpenHarvestWindow(",
                "private void CloseHarvestWindow(",
                "private void PollHarvestActivity(Vessel v)",
            })
                Assert.Contains("BuildConverterInputNames()", FarWatchSource.Body(src, sig));
            string build = FarWatchSource.Body(src, "private List<string> BuildConverterInputNames()");
            Assert.Contains("RouteHarvestCapture.AddConverterInputNames(", build);
            string read = FarWatchSource.Body(src, "internal static void ReadHarvestConverterFlow(");
            Assert.Contains("c.inputList", read);
            Assert.Contains("c.outputList", read);
            Assert.Contains("ModuleResourceHarvester", read);
        }

        // ---------- Plausibility bound (HARVEST-ROUTE-PLAUSIBILITY-CAP) ----------

        private static HarvestConverterRate Drill(double efficiency, double abundance, double multiplier)
        {
            return new HarvestConverterRate
            {
                Kind = HarvestConverterKind.Drill,
                ResourceName = "Ore",
                Efficiency = efficiency,
                Abundance = abundance,
                Multiplier = multiplier
            };
        }

        private static HarvestConverterRate Recipe(double multiplier, params (string name, double ratio)[] outputs)
        {
            var list = new List<KeyValuePair<string, double>>();
            foreach (var (name, ratio) in outputs)
                list.Add(new KeyValuePair<string, double>(name, ratio));
            return new HarvestConverterRate
            {
                Kind = HarvestConverterKind.Recipe,
                Outputs = list,
                Multiplier = multiplier
            };
        }

        // catches: a running AND an idle drill counted differently - the bound
        // sums every converter, so a drill switched on inside the window is covered.
        [Fact]
        public void ComputePlausibleRates_SumsDrillsAndRecipeOutputs()
        {
            Dictionary<string, double> rates = RouteHarvestCapture.ComputePlausibleRates(
                new List<HarvestConverterRate>
                {
                    Drill(1.5, 0.1, 0.25),
                    Drill(1.5, 0.1, 0.25),
                    Recipe(0.5, ("LiquidFuel", 0.9), ("ElectricCharge", 2.0)),
                    new HarvestConverterRate { Kind = HarvestConverterKind.NoResourceOutput, Multiplier = 1.0 }
                });

            Assert.NotNull(rates);
            Assert.Equal(0.075, rates["Ore"], 9);
            Assert.Equal(0.45, rates["LiquidFuel"], 9);
            Assert.Equal(1.0, rates["ElectricCharge"], 9);
            Assert.Equal(3, rates.Count);
        }

        // catches: an unmodeled converter (an atmospheric harvester, a modded subclass)
        // silently bounding Ore at 0 - one unmodeled converter must leave the whole
        // window unbounded.
        [Fact]
        public void ComputePlausibleRates_UnmodeledConverter_Unbounded()
        {
            Assert.Null(RouteHarvestCapture.ComputePlausibleRates(new List<HarvestConverterRate>
            {
                Drill(1.5, 0.1, 1.0),
                new HarvestConverterRate { Kind = HarvestConverterKind.Unmodeled, Multiplier = 1.0 }
            }));
        }

        [Fact]
        public void ComputePlausibleRates_UnusableFigure_Unbounded()
        {
            Assert.Null(RouteHarvestCapture.ComputePlausibleRates(
                new List<HarvestConverterRate> { Drill(double.NaN, 0.1, 1.0) }));
            Assert.Null(RouteHarvestCapture.ComputePlausibleRates(
                new List<HarvestConverterRate> { Drill(1.5, 0.1, -1.0) }));
            Assert.Null(RouteHarvestCapture.ComputePlausibleRates(
                new List<HarvestConverterRate> { Recipe(1.0, ("Ore", double.PositiveInfinity)) }));
        }

        [Fact]
        public void ComputePlausibleRates_NoResourceProducer_EmptyButBounded()
        {
            Dictionary<string, double> rates = RouteHarvestCapture.ComputePlausibleRates(
                new List<HarvestConverterRate>
                {
                    new HarvestConverterRate { Kind = HarvestConverterKind.NoResourceOutput, Multiplier = 1.0 }
                });
            Assert.NotNull(rates);
            Assert.Empty(rates);
        }

        // ---------- Asteroid / comet drill (ROCK-DRILL-HARVEST-UNCAPPED) ----------

        private static List<KeyValuePair<string, double>> Rock(params (string name, double abundance)[] pairs)
        {
            var list = new List<KeyValuePair<string, double>>();
            foreach (var (name, abundance) in pairs)
                list.Add(new KeyValuePair<string, double>(name, abundance));
            return list;
        }

        // catches: a rock drill on a vessel with a rock aboard leaving the window
        // unbounded - the stock rate is abundance x Efficiency x multiplier per rock resource.
        [Fact]
        public void SpaceObjectDrill_WithRockAboard_IsBoundedAtAbundanceTimesEfficiency()
        {
            HarvestConverterRate drill = RouteHarvestCapture.BuildSpaceObjectDrillRate(
                efficiency: 1.5, multiplier: 0.5, Rock(("Ore", 0.8)), out int substituted);

            Assert.Equal(HarvestConverterKind.SpaceObjectDrill, drill.Kind);
            Assert.Equal(0, substituted);
            Dictionary<string, double> rates = RouteHarvestCapture.ComputePlausibleRates(
                new List<HarvestConverterRate> { drill, Drill(1.0, 0.1, 1.0) });
            Assert.NotNull(rates);
            // 0.8 x 1.5 x 0.5 = 0.6 from the rock, plus the surface drill's 0.1.
            Assert.Equal(0.7, rates["Ore"], 9);
            Assert.Single(rates);
        }

        [Fact]
        public void SpaceObjectDrill_NoRockOfItsKind_ProducesNothingButStaysBounded()
        {
            HarvestConverterRate drill = RouteHarvestCapture.BuildSpaceObjectDrillRate(
                1.5, 1.0, null, out int substituted);

            Assert.Equal(HarvestConverterKind.NoResourceOutput, drill.Kind);
            Assert.Equal(0, substituted);
            Dictionary<string, double> rates = RouteHarvestCapture.ComputePlausibleRates(
                new List<HarvestConverterRate> { drill });
            Assert.NotNull(rates);
            Assert.Empty(rates);
        }

        // catches: two rocks aboard summed - the drill mines one rock, so the bound is the
        // per-resource maximum, and every resource of the rock gets its own rate.
        [Fact]
        public void SpaceObjectDrill_TwoRocks_TakesPerResourceMaximum()
        {
            HarvestConverterRate drill = RouteHarvestCapture.BuildSpaceObjectDrillRate(
                1.0, 1.0, Rock(("Ore", 0.3), ("Ore", 0.6), ("XenonGas", 0.05)), out int substituted);

            Assert.Equal(0, substituted);
            Dictionary<string, double> rates = RouteHarvestCapture.ComputePlausibleRates(
                new List<HarvestConverterRate> { drill });
            Assert.Equal(0.6, rates["Ore"], 9);
            Assert.Equal(0.05, rates["XenonGas"], 9);
            Assert.Equal(2, rates.Count);
        }

        // catches: an unreadable abundance unbounding the window - it is credited the
        // conservative fallback (at or above any stock abundance) instead.
        [Fact]
        public void SpaceObjectDrill_UnreadableAbundance_CreditsTheConservativeFallback()
        {
            HarvestConverterRate drill = RouteHarvestCapture.BuildSpaceObjectDrillRate(
                2.0, 1.0, Rock(("Ore", double.NaN), ("", 0.4)), out int substituted);

            Assert.Equal(1, substituted);
            Assert.Single(drill.Outputs);
            Dictionary<string, double> rates = RouteHarvestCapture.ComputePlausibleRates(
                new List<HarvestConverterRate> { drill });
            Assert.NotNull(rates);
            Assert.Equal(RouteHarvestCapture.RockAbundanceFallback * 2.0, rates["Ore"], 9);
        }

        [Fact]
        public void SpaceObjectDrill_RockWithNoResourceModule_ProducesNothing()
        {
            HarvestConverterRate drill = RouteHarvestCapture.BuildSpaceObjectDrillRate(
                1.0, 1.0, Rock(), out int substituted);

            Assert.Equal(HarvestConverterKind.SpaceObjectDrill, drill.Kind);
            Dictionary<string, double> rates = RouteHarvestCapture.ComputePlausibleRates(
                new List<HarvestConverterRate> { drill });
            Assert.NotNull(rates);
            Assert.Empty(rates);
        }

        [Fact]
        public void SpaceObjectDrill_UnusableEfficiency_Unbounded()
        {
            HarvestConverterRate drill = RouteHarvestCapture.BuildSpaceObjectDrillRate(
                double.NaN, 1.0, Rock(("Ore", 0.5)), out _);
            Assert.Null(RouteHarvestCapture.ComputePlausibleRates(
                new List<HarvestConverterRate> { drill }));
        }

        // A catch-up burst from a rock drill is now capped like a surface drill's.
        [Fact]
        public void SpaceObjectDrill_CatchUpBurst_IsCappedToRateTimesWindow()
        {
            HarvestConverterRate drill = RouteHarvestCapture.BuildSpaceObjectDrillRate(
                1.0, 1.0, Rock(("Ore", 0.5)), out _);
            Dictionary<string, double> rates = RouteHarvestCapture.ComputePlausibleRates(
                new List<HarvestConverterRate> { drill });
            double limit = RouteHarvestCapture.ComputePlausibleLimit(rates, "Ore", 60.0);
            Assert.Equal(0.5 * 60.0 * RouteHarvestCapture.PlausibilityMargin, limit, 9);
            Assert.True(limit < 0.5 * 6.0 * 3600.0);
        }

        [Fact]
        public void DescribeSpaceObjectDrillRate_IsInvariantAndNamesTheRock()
        {
            var prior = System.Threading.Thread.CurrentThread.CurrentCulture;
            try
            {
                System.Threading.Thread.CurrentThread.CurrentCulture =
                    System.Globalization.CultureInfo.GetCultureInfo("de-DE");
                var raw = Rock(("Ore", 0.25), ("Ore", double.NaN));
                HarvestConverterRate drill = RouteHarvestCapture.BuildSpaceObjectDrillRate(
                    1.5, 0.5, raw, out int substituted);
                string text = RouteHarvestCapture.DescribeSpaceObjectDrillRate(drill, raw, substituted);
                Assert.Equal(
                    "kind=SpaceObjectDrill efficiency=1.5 multiplier=0.5 rock=[Ore:1] rockModules=2 substituted=1",
                    text);
                Assert.Contains("rock=none rockModules=0",
                    RouteHarvestCapture.DescribeSpaceObjectDrillRate(
                        RouteHarvestCapture.BuildSpaceObjectDrillRate(1.0, 1.0, null, out int none), null, none));
            }
            finally
            {
                System.Threading.Thread.CurrentThread.CurrentCulture = prior;
            }
        }

        [Fact]
        public void MergePlausibleRates_TakesLargerPerResource_NullWins()
        {
            var open = new Dictionary<string, double> { ["Ore"] = 0.01, ["LiquidFuel"] = 0.5 };
            var close = new Dictionary<string, double> { ["Ore"] = 0.05 };

            Dictionary<string, double> merged = RouteHarvestCapture.MergePlausibleRates(open, close);
            Assert.Equal(0.05, merged["Ore"], 9);
            Assert.Equal(0.5, merged["LiquidFuel"], 9);
            Assert.Null(RouteHarvestCapture.MergePlausibleRates(open, null));
            Assert.Null(RouteHarvestCapture.MergePlausibleRates(null, close));
        }

        [Fact]
        public void ComputePlausibleLimit_RateTimesSecondsTimesMargin()
        {
            var rates = new Dictionary<string, double> { ["Ore"] = 0.2 };
            Assert.Equal(0.2 * 100.0 * RouteHarvestCapture.PlausibilityMargin,
                RouteHarvestCapture.ComputePlausibleLimit(rates, "Ore", 100.0), 9);
            // No producer in a bounded set, zero or negative duration: nothing plausible.
            Assert.Equal(0.0, RouteHarvestCapture.ComputePlausibleLimit(rates, "LiquidFuel", 100.0));
            Assert.Equal(0.0, RouteHarvestCapture.ComputePlausibleLimit(rates, "Ore", 0.0));
            Assert.Equal(0.0, RouteHarvestCapture.ComputePlausibleLimit(rates, "Ore", -5.0));
            Assert.True(double.IsPositiveInfinity(
                RouteHarvestCapture.ComputePlausibleLimit(null, "Ore", 100.0)));
        }

        // catches (the ruling's scenario): a stock catch-up burst landing inside
        // a short window credited in full - 500 Ore in 100 s from a drill that
        // makes 0.2 Ore/s is capped at 0.2 x 100 x margin.
        [Fact]
        public void ComputeWindowPlausibleHarvest_CatchUpBurst_Capped()
        {
            ResourceTransferability.DefinitionLookupOverrideForTesting = _ => true;
            RouteHarvestWindow window = OpenTestWindow(ut: 1000.0,
                startManifest: Res(("Ore", 0.0)), atRecordingStart: true);
            window.PlausibleRates = new Dictionary<string, double> { ["Ore"] = 0.2 };
            RouteHarvestCapture.CloseWindow(window, 1100.0, Res(("Ore", 500.0)), atRecordingStop: false);

            Assert.Equal(500.0, RouteHarvestCapture.ComputeWindowHarvestedManifest(window)["Ore"], 6);
            Assert.Equal(0.2 * 100.0 * RouteHarvestCapture.PlausibilityMargin,
                RouteHarvestCapture.ComputeWindowPlausibleHarvest(window)["Ore"], 6);
        }

        [Fact]
        public void ComputeWindowPlausibleHarvest_WithinRate_Unchanged()
        {
            ResourceTransferability.DefinitionLookupOverrideForTesting = _ => true;
            RouteHarvestWindow window = OpenTestWindow(ut: 1000.0, startManifest: Res(("Ore", 0.0)));
            window.PlausibleRates = new Dictionary<string, double> { ["Ore"] = 0.2 };
            RouteHarvestCapture.CloseWindow(window, 1100.0, Res(("Ore", 20.0)), atRecordingStop: false);

            Assert.Equal(20.0, RouteHarvestCapture.ComputeWindowPlausibleHarvest(window)["Ore"], 6);
        }

        // catches: a window recorded before the bound existed (no rates) being
        // capped to 0 - an unbounded window credits its witnessed harvest.
        [Fact]
        public void ComputeWindowPlausibleHarvest_NoRates_Uncapped()
        {
            ResourceTransferability.DefinitionLookupOverrideForTesting = _ => true;
            RouteHarvestWindow window = OpenTestWindow(ut: 1000.0, startManifest: Res(("Ore", 0.0)));
            RouteHarvestCapture.CloseWindow(window, 1001.0, Res(("Ore", 500.0)), atRecordingStop: false);

            Assert.Null(window.PlausibleRates);
            Assert.Equal(500.0, RouteHarvestCapture.ComputeWindowPlausibleHarvest(window)["Ore"], 6);
        }

        [Fact]
        public void HarvestWindow_DeepClone_CopiesPlausibleRates()
        {
            RouteHarvestWindow window = OpenTestWindow();
            window.PlausibleRates = new Dictionary<string, double> { ["Ore"] = 0.2 };

            RouteHarvestWindow clone = window.DeepClone();
            window.PlausibleRates["Ore"] = 9.0;

            Assert.Equal(0.2, clone.PlausibleRates["Ore"], 9);
        }
    }
}
