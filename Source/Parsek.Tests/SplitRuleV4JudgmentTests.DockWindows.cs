using System.Collections.Generic;
using System.Linq;
using Parsek.Logistics;
using Xunit;

namespace Parsek.Tests
{
    public partial class SplitRuleV4JudgmentTests
    {
        // A ship saved while docked and flown on in the saved recording itself (back within the
        // switch window): the real commit keeps the saved row, open window and all, and the row it
        // appends takes the window the undock closed.
        // catches: the closed window lost at that commit, written into the saved row, or read as a
        // second dock.
        [Fact]
        public void LaterFlight_UndockOfADockSavedWhileDocked_TheAppendedRowHoldsTheClosedWindow()
        {
            Recording docked = Build("dck", 0, Lko(600));
            Terminal(docked, docked.EndUT);
            docked.RouteConnectionWindows = new List<RouteConnectionWindow>
            {
                new RouteConnectionWindow { WindowId = "dock-100-target-7", DockUT = 100.0, UndockUT = double.NaN },
            };
            var tree = new RecordingTree { Id = "tp-dck", TreeName = "dck", RootRecordingId = "dck", ActiveRecordingId = "dck" };
            tree.AddOrReplaceRecording(docked);
            CommitThroughTheRealPath(tree);
            CommittedListOptimizer.RunOptimizationPass();
            RecordingTree stored = Stored(tree.Id);
            Recording row = stored.Recordings.Values.Single(r => r.RouteConnectionWindows?.Count > 0);

            RecordingTree live = LiveCopy(stored);
            Recording liveRow = live.Recordings[row.RecordingId];
            FlyOn(liveRow, Build("dck-later", SplitRuleV4.CommitEndOf(row), Lko(300)));
            Terminal(liveRow, liveRow.EndUT);
            double undockUT = liveRow.EndUT;
            liveRow.RouteConnectionWindows.Single().UndockUT = undockUT;
            live.ActiveRecordingId = liveRow.RecordingId;
            Assert.True(TreeCommitService.CommitTree(live));
            CommittedListOptimizer.RunOptimizationPass();

            RecordingTree after = Stored(tree.Id);
            Assert.False(after.Recordings[row.RecordingId].RouteConnectionWindows.Single().IsComplete);
            Recording holder = after.Recordings.Values.Single(
                r => r.RouteConnectionWindows?.Any(w => w.IsComplete) == true);
            Assert.NotEqual(row.RecordingId, holder.RecordingId);
            RouteConnectionWindow read = RouteWindowPairs.WindowsOf(
                after.Recordings, after.Recordings[row.RecordingId], null).Single();
            Assert.Equal(undockUT, read.UndockUT);
            Assert.Empty(RouteWindowPairs.WindowsOf(after.Recordings, holder, null));
        }
    }
}
