using System;
using System.IO;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The click-outside commit of the inline text fields in the Logistics, Recordings and
    /// Missions tables: the commit waits for the Layout pass, and the click and the field are
    /// compared in one coordinate space.
    /// </summary>
    public class InlineEditClickAwayTests
    {
        private static InlineEditClickAway WithField()
        {
            var away = new InlineEditClickAway();
            away.RecordField(new Rect(100f, 50f, 200f, 20f));
            return away;
        }

        // catches: committing on the click's own pass, whose controls Unity has already laid out.
        [Fact]
        public void ClickOutside_CommitsOnTheNextLayoutPass_Once()
        {
            InlineEditClickAway away = WithField();

            Assert.False(away.TakeCommit("r1", EventType.MouseDown, clickedOutside: true));
            Assert.True(away.IsQueued);
            Assert.False(away.TakeCommit("r1", EventType.Repaint, clickedOutside: false));
            Assert.True(away.TakeCommit("r1", EventType.Layout, clickedOutside: false));
            Assert.False(away.TakeCommit("r1", EventType.Layout, clickedOutside: false));
        }

        [Fact]
        public void ClickInside_QueuesNothing()
        {
            InlineEditClickAway away = WithField();
            Assert.False(away.TakeCommit("r1", EventType.MouseDown, clickedOutside: false));
            Assert.False(away.TakeCommit("r1", EventType.Layout, clickedOutside: false));
        }

        // catches: a commit queued for one edit landing on the edit opened after it.
        [Fact]
        public void QueuedCommit_IsDroppedWhenTheEditChangedOrEnded()
        {
            InlineEditClickAway changed = WithField();
            changed.TakeCommit("r1", EventType.MouseDown, clickedOutside: true);
            Assert.False(changed.TakeCommit("r2", EventType.Layout, clickedOutside: false));
            Assert.False(changed.IsQueued);

            InlineEditClickAway ended = WithField();
            ended.TakeCommit("r1", EventType.MouseDown, clickedOutside: true);
            Assert.False(ended.TakeCommit(null, EventType.Layout, clickedOutside: false));
            Assert.False(ended.TakeCommit("r1", EventType.Layout, clickedOutside: false));

            InlineEditClickAway reset = WithField();
            reset.TakeCommit("r1", EventType.MouseDown, clickedOutside: true);
            reset.Reset();
            Assert.False(reset.TakeCommit("r1", EventType.Layout, clickedOutside: false));
        }

        [Fact]
        public void IsOutside_ComparesWithTheRecordedField_AndNeedsOne()
        {
            InlineEditClickAway away = WithField();
            Assert.False(away.IsOutside(new Vector2(150f, 60f)));
            Assert.True(away.IsOutside(new Vector2(150f, 75f)));

            away.Reset();
            Assert.False(away.IsOutside(new Vector2(150f, 75f)));
        }

        [Fact]
        public void ActiveRenameKey_TellsTheTwoRecordingsEditorsApart()
        {
            Assert.Null(RecordingsTableUI.ActiveRenameKey(null, null));
            Assert.Equal("recording:x", RecordingsTableUI.ActiveRenameKey("x", null));
            Assert.Equal("folder:x", RecordingsTableUI.ActiveRenameKey(null, "x"));
        }

        private static string UiSource(Func<string, string> readAll)
        {
            string root = Path.GetFullPath(Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", ".."));
            return SourceScanText.StripCSharpComments(readAll(
                Path.Combine(root, "Source", "Parsek", "UI"))).Replace("\r\n", "\n");
        }

        // catches: a scrolled table's field going back to a raw rect tested against the
        // window's mouse position, or a rename back to committing on the click.
        [Fact]
        public void SourceGate_ScrolledTablesTestClicksThroughTheHelper()
        {
            string logistics = UiSource(LogisticsWindowUISourceFiles.ReadAll);
            string recordings = UiSource(RecordingsTableUISourceFiles.ReadAll);
            string missions = UiSource(MissionsWindowUISourceFiles.ReadAll);

            foreach (string src in new[] { logistics, recordings, missions })
                Assert.DoesNotMatch(@"(?i)(edit|rename|renamingroute)rect\s*\.\s*Contains\s*\(", src);

            Assert.Contains("if (renameClickAway.TakeCommit(renamingRouteId))", logistics);
            Assert.Contains("intervalClickAway.IsClickOutside()", logistics);
            Assert.Contains("if (renameClickAway.TakeCommit(ActiveRenameKey(renamingRecordingId, renamingGroup)))",
                recordings);
            Assert.Contains("loopPeriodClickAway.IsClickOutside()", recordings);
            Assert.Contains("if (missionRenameClickAway.TakeCommit(renamingMissionId))", missions);
            Assert.Contains("if (vesselRenameClickAway.TakeCommit(renamingVesselKey))", missions);
            Assert.Contains("loopPeriodClickAway.IsClickOutside()", missions);
        }

        // catches: the deferred route-name commit taking the keyboard from the field the
        // player clicked into.
        [Fact]
        public void SourceGate_TheDeferredRouteRenameLeavesTheKeyboardAlone()
        {
            Assert.Contains(
                "CommitRouteRename(FindRouteById(routes, renamingRouteId), releaseKeyboard: false);",
                UiSource(LogisticsWindowUISourceFiles.ReadAll));
        }
    }
}
