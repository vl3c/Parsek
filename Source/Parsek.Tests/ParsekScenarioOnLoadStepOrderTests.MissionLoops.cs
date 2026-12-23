using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    // The start date of a mission's loop across the real OnLoad of each load kind that keeps the
    // missions in memory (todo DESIGN-REVIEW-2026-12-23 S9-G4).
    public partial class ParsekScenarioOnLoadStepOrderTests
    {
        private const double LoopTickedUT = 5000.0;

        // Runs one load at `clockUT` with a looping mission whose Loop was ticked at 5000 and
        // returns that mission's loop start date after the load.
        private double LoopAnchorAfterLoad(string kind, double clockUT, bool duringRewatch = false,
            bool looping = true)
        {
            Scenario scenario = Scenarios().Single(s => s.Kind == kind);
            Action arm = scenario.Arm;
            Mission mission = null;
            double after = double.NaN;
            scenario.Arm = () =>
            {
                MissionStore.ResetForTesting();
                RecordingStore.AddCommittedTreeForTesting(new RecordingTree { Id = "tree-loop", TreeName = "Mun Tanker" });
                MissionStore.EnsureDefaultsForTrees(RecordingStore.CommittedTrees);
                mission = MissionStore.FindOriginalMission("tree-loop");
                MissionStore.SetLoopEnabled(mission, true, LoopTickedUT);
                mission.LoopPlayback = looping;
                KerbalsModule.LoadedSaveUTProviderForTesting = () => clockUT;
                if (duringRewatch)
                {
                    RewatchSession.RealtimeForTesting = () => 0f;
                    RewatchSession.SetStateForTesting(RewatchState.Rewinding, "tree-loop", "rec-root");
                }
                arm?.Invoke();
                if (kind == "PlainRewind")
                    RewindContext.SetAdjustedUT(clockUT);
            };
            scenario.AfterLoad = () => after = mission.LoopAnchorUT;
            try
            {
                List<string> rows = RunScenario(scenario);
                Assert.DoesNotContain(rows, r => r.StartsWith("threw ", StringComparison.Ordinal));
            }
            finally
            {
                KerbalsModule.LoadedSaveUTProviderForTesting = null;
                RewatchSession.ResetForTesting();
                MissionStore.ResetForTesting();
            }
            return after;
        }

        // catches: a loop silent after going back in time, until the clock passes the date its
        // Loop box was ticked on.
        [Theory]
        [InlineData("PlainRewind")]
        [InlineData("ReFlyStart")]
        [InlineData("DiscardReFly")]
        [InlineData("StockRevert")]
        [InlineData("QuickloadFlight")]
        [InlineData("InSessionOther")]
        public void ALoadToBeforeLoopWasTicked_StartsTheLoopAtTheLoadedClock(string kind)
        {
            Assert.Equal(1000.0, LoopAnchorAfterLoad(kind, clockUT: 1000.0));
            Assert.Contains(logLines, l => l.Contains("[INFO][Mission]")
                && l.Contains("loop start date moved back") && l.Contains("Mun Tanker"));
        }

        // catches: an ordinary scene change (or a load that lands later) restarting every loop.
        [Theory]
        [InlineData("PlainRewind")]
        [InlineData("InSessionOther")]
        public void ALoadAtOrAfterTheLoopWasTicked_KeepsItsStartDate(string kind)
        {
            Assert.Equal(LoopTickedUT, LoopAnchorAfterLoad(kind, clockUT: 5000.0));
            Assert.Equal(LoopTickedUT, LoopAnchorAfterLoad(kind, clockUT: 9000.0));
            Assert.DoesNotContain(logLines, l => l.Contains("loop start date moved back"));
        }

        // catches: an unreadable clock read as "the start of time".
        [Fact]
        public void ALoadWithNoReadableClock_KeepsTheStartDate()
        {
            Assert.Equal(LoopTickedUT, LoopAnchorAfterLoad("InSessionOther", clockUT: double.NaN));
        }

        // catches: a Mission Rewatch, which goes back on purpose and puts the save back when it
        // ends, moving the player's loops.
        [Fact]
        public void ARewatchsOwnRewind_LeavesTheLoopsAlone()
        {
            Assert.Equal(LoopTickedUT, LoopAnchorAfterLoad("PlainRewind", clockUT: 1000.0, duringRewatch: true));
        }

        // catches: a mission whose loop is off written to (its next tick stamps it anyway).
        [Fact]
        public void AMissionThatDoesNotLoop_IsNotTouched()
        {
            Assert.Equal(LoopTickedUT, LoopAnchorAfterLoad("InSessionOther", clockUT: 1000.0, looping: false));
        }
    }
}
