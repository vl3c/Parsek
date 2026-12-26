using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The inline edit fields: a press inside the open field moves the caret, a press outside
    /// commits, and closing a period field whose text was not touched leaves the stored seconds
    /// alone (the shown text is rounded).
    /// </summary>
    [Collection("Sequential")]
    public class EditFieldClickAwayTests : IDisposable
    {
        private const BindingFlags F = BindingFlags.NonPublic | BindingFlags.Instance;

        public EditFieldClickAwayTests() { ParsekLog.SuppressLogging = true; }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        [Theory]
        [InlineData(110f, 210f, false)]  // inside: the caret moves, the edit stays open
        [InlineData(99f, 210f, true)]
        [InlineData(110f, 231f, true)]
        public void EndsEdit_OnlyForAPressOutsideTheField(float x, float y, bool expected)
            => Assert.Equal(expected,
                EditFieldClickAway.EndsEdit(new Rect(100f, 200f, 80f, 30f), new Vector2(x, y)));

        [Fact]
        public void EndsEdit_NeverBeforeTheFieldWasMeasured()
            => Assert.False(EditFieldClickAway.EndsEdit(default(Rect), new Vector2(5f, 5f)));

        [Fact]
        public void AtScreenPoint_KeepsTheSizeAndMovesTheOrigin()
        {
            // A field 20 px into a list scrolled 400 px down: its content y is 900, on screen 700.
            Rect r = EditFieldClickAway.AtScreenPoint(new Rect(20f, 900f, 60f, 22f), new Vector2(520f, 700f));
            Assert.Equal(new Rect(520f, 700f, 60f, 22f), r);
            Assert.False(EditFieldClickAway.EndsEdit(r, new Vector2(530f, 710f)));
        }

        /// <summary>GetLastRect answers a 1x1 dummy outside Repaint, so no window keeps an edit
        /// field's rect from it directly.</summary>
        [Fact]
        public void EveryEditFieldRect_IsCapturedThroughTheHelper()
        {
            string ui = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                "..", "..", "..", "..", "..", "Source", "Parsek", "UI"));
            string[] captures = Directory.GetFiles(ui, "*.cs").SelectMany(p => SourceScanText.ReadCode(p).Split('\n'))
                .Where(l => l.Contains("EditFieldClickAway.CaptureLastControl(ref ")).ToArray();
            Assert.True(captures.Length >= 9, "edit fields captured: " + captures.Length);
            string[] raw = Directory.GetFiles(ui, "*.cs")
                .SelectMany(p => SourceScanText.ReadCode(p).Split('\n').Select(l => Path.GetFileName(p) + ": " + l.Trim()))
                .Where(l => (l.Contains("EditRect =") || l.Contains("RenameRect ="))
                    && l.Contains("GetLastRect()"))
                .ToArray();
            Assert.Empty(raw);
        }

        /// <summary>The captured rect is in screen space and the event's pointer is not, so
        /// only the helper compares the two.</summary>
        [Fact]
        public void EveryEditFieldPress_IsTestedThroughTheHelper()
        {
            string ui = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                "..", "..", "..", "..", "..", "Source", "Parsek", "UI"));
            string[] raw = Directory.GetFiles(ui, "*.cs", SearchOption.AllDirectories)
                .SelectMany(p => File.ReadAllLines(p).Select(l => Path.GetFileName(p) + ": " + l.Trim()))
                .Where(l => l.IndexOf("EditRect.Contains(", StringComparison.OrdinalIgnoreCase) >= 0
                    || l.IndexOf("RenameRect.Contains(", StringComparison.OrdinalIgnoreCase) >= 0)
                .ToArray();
            Assert.Empty(raw);
        }

        // catches: a rename committing on the press's own pass, whose controls Unity has
        // already laid out (the GUIClip error).
        [Fact]
        public void TakeCommitOnLayout_AnswersOnTheNextLayoutPassOnly_Once()
        {
            string queued = null;
            Assert.False(EditFieldClickAway.TakeCommitOnLayout(ref queued, "r1", EventType.MouseDown, true));
            Assert.False(EditFieldClickAway.TakeCommitOnLayout(ref queued, "r1", EventType.Repaint, false));
            Assert.True(EditFieldClickAway.TakeCommitOnLayout(ref queued, "r1", EventType.Layout, false));
            Assert.False(EditFieldClickAway.TakeCommitOnLayout(ref queued, "r1", EventType.Layout, false));
        }

        [Theory]
        [InlineData("r1", false)]  // a press inside the field
        [InlineData("r2", true)]   // another edit opened by the same press
        [InlineData(null, true)]   // the edit already ended
        public void TakeCommitOnLayout_CommitsOnlyTheEditThatWasLeft(string openAtLayout, bool pressedOutside)
        {
            string queued = null;
            EditFieldClickAway.TakeCommitOnLayout(ref queued, "r1", EventType.MouseDown, pressedOutside);
            Assert.False(EditFieldClickAway.TakeCommitOnLayout(ref queued, openAtLayout, EventType.Layout, false));
            Assert.Null(queued);
        }

        /// <summary>The renames change what their window draws, so none of them commits on the
        /// press itself.</summary>
        [Fact]
        public void EveryRename_CommitsThroughTheLayoutPass()
        {
            string all = SourceScanText.StripCSharpComments(
                LogisticsWindowUISourceFiles.ReadAll(UiFolder)
                + RecordingsTableUISourceFiles.ReadAll(UiFolder)
                + MissionsWindowUISourceFiles.ReadAll(UiFolder));
            Assert.Equal(4, System.Text.RegularExpressions.Regex.Matches(
                all, @"EditFieldClickAway\.TakeCommitOnLayout\(").Count);
            Assert.DoesNotMatch(@"IsPressOutside\((renamingRouteRect|active\w*RenameRect)\)", all);
            Assert.Contains("renamingRouteId), releaseKeyboard: false);", all);
        }

        private static string UiFolder => Path.GetFullPath(Path.Combine(
            AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "..", "Source", "Parsek", "UI"));

        [Theory]
        [InlineData(45.0, LoopTimeUnit.Sec)]
        [InlineData(45.0, LoopTimeUnit.Min)]    // shown as 0.8 min, which is 48 s
        [InlineData(5000.0, LoopTimeUnit.Hour)] // shown as 1.4 hr, which is 5040 s
        [InlineData(30.0, LoopTimeUnit.Hour)]   // shown as 0.0 hr, below the shortest period
        public void MissionPeriod_UntouchedEdit_KeepsTheStoredSeconds(double seconds, LoopTimeUnit unit)
        {
            var mission = new Mission("m", "t", "M") { LoopIntervalSeconds = seconds, LoopTimeUnit = unit };
            CommitMission(mission, ParsekUI.FormatStoredLoopSeconds(seconds, unit));
            Assert.Equal(seconds, mission.LoopIntervalSeconds, 3);
        }

        [Fact]
        public void MissionPeriod_TypedValue_IsStored()
        {
            var mission = new Mission("m", "t", "M")
                { LoopIntervalSeconds = 45, LoopTimeUnit = LoopTimeUnit.Min };
            CommitMission(mission, "1.5");
            Assert.Equal(90, mission.LoopIntervalSeconds, 3);
        }

        [Theory]
        [InlineData(45f, LoopTimeUnit.Sec, null, 45.0)]
        [InlineData(45f, LoopTimeUnit.Min, null, 45.0)]
        [InlineData(5000f, LoopTimeUnit.Hour, null, 5000.0)]
        [InlineData(45f, LoopTimeUnit.Min, "2", 120.0)]
        public void SettingsAutoPeriod_StoresOnlyATypedValue(
            float seconds, LoopTimeUnit unit, string typed, double expected)
        {
            var s = new ParsekSettings { autoLoopIntervalSeconds = seconds };
            s.AutoLoopDisplayUnit = unit;
            var window = new SettingsWindowUI(null);
            typeof(SettingsWindowUI).GetField("settingsAutoLoopText", F)
                .SetValue(window, typed ?? ParsekUI.FormatStoredLoopSeconds(seconds, unit));
            RunCommit(() => typeof(SettingsWindowUI).GetMethod("CommitAutoLoopEdit", F)
                .Invoke(window, new object[] { s }));
            Assert.Equal(expected, (double)s.autoLoopIntervalSeconds, 3);
        }

        [Theory]
        [InlineData(45.7, LoopTimeUnit.Sec, null, 45.7)] // shown as whole seconds
        [InlineData(45.0, LoopTimeUnit.Min, null, 45.0)]
        [InlineData(45.0, LoopTimeUnit.Min, "2", 120.0)]
        public void RecordingPeriod_StoresOnlyATypedValue(
            double seconds, LoopTimeUnit unit, string typed, double expected)
        {
            var rec = new Recording
                { RecordingId = "r", VesselName = "V", LoopIntervalSeconds = seconds, LoopTimeUnit = unit };
            var table = new RecordingsTableUI(null);
            typeof(RecordingsTableUI).GetField("loopPeriodFocusedRi", F).SetValue(table, 0);
            typeof(RecordingsTableUI).GetField("loopPeriodEditText", F).SetValue(table,
                typed ?? RecordingsTableUI.FormatLoopPeriodEditStartText(seconds, unit));
            RunCommit(() => typeof(RecordingsTableUI).GetMethod("CommitLoopPeriodEdit", F)
                .Invoke(table, new object[] { new[] { rec } }));
            Assert.Equal(expected, rec.LoopIntervalSeconds, 3);
        }

        // catches: a commit that moves the rows while a period field is open, after which the
        // typed period landed on whichever recording now holds that row.
        [Theory]
        [InlineData("r", 120.0)]
        [InlineData("another", 45.0)]
        public void RecordingPeriod_OnlyLandsOnTheRecordingItWasOpenedOn(
            string openedOn, double expected)
        {
            var rec = new Recording
                { RecordingId = "r", VesselName = "V", LoopIntervalSeconds = 45.0, LoopTimeUnit = LoopTimeUnit.Min };
            var table = new RecordingsTableUI(null);
            FieldInfo row = typeof(RecordingsTableUI).GetField("loopPeriodFocusedRi", F);
            row.SetValue(table, 0);
            typeof(RecordingsTableUI).GetField("loopPeriodEditRecordingId", F).SetValue(table, openedOn);
            typeof(RecordingsTableUI).GetField("loopPeriodEditText", F).SetValue(table, "2");
            RunCommit(() => typeof(RecordingsTableUI).GetMethod("CommitLoopPeriodEdit", F)
                .Invoke(table, new object[] { new[] { rec } }));
            Assert.Equal(expected, rec.LoopIntervalSeconds, 3);
            Assert.Equal(-1, row.GetValue(table));
        }

        private static void CommitMission(Mission mission, string text)
            => typeof(MissionsWindowUI).GetMethod("CommitMissionLoopPeriod",
                BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, new object[] { mission, text });

        // The keyboard-focus release after the write is a Unity call.
        private static void RunCommit(Action commit)
        {
            try { commit(); }
            catch (TargetInvocationException ex) when (ex.InnerException is SecurityException
                || ex.InnerException is MissingMethodException) { }
        }
    }
}
