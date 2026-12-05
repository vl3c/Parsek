using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Identical Timeline rows at the same time draw as one row with an "(xN)" count
    /// (owner request 2026-12-04): a tourism contract's per-tourist objectives share the
    /// contract's title and reward, so four separately paid objectives read as four copies
    /// of one line.
    /// </summary>
    [Collection("Sequential")]
    public class TimelineRepeatedRowsTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public TimelineRepeatedRowsTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekTimeFormat.KerbinTimeOverrideForTesting = true;
            RecordingStore.ResetForTesting();
        }

        public void Dispose()
        {
            RecordingStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            ParsekTimeFormat.ResetForTesting();
        }

        private const string TourTitle = "Ferry two tourists safely to their destination and back.";

        private static GameAction Objective(double ut, string paramId, int seq)
        {
            return new GameAction
            {
                UT = ut,
                Type = GameActionType.ContractParameterComplete,
                ContractId = "1417853e-fda4-478b-8db9-647741cbdbc7",
                ContractTitle = TourTitle,
                ContractParameterId = paramId,
                FundsReward = 1950f,
                RecordingId = "5fdccc61e4ce4e9ca202a8597e1796fc",
                Sequence = seq,
                CaptureSequence = 473 + seq,
                Effective = true,
            };
        }

        private static TimelineEntry Row(double ut, string text,
            TimelineEntryType type = TimelineEntryType.FundsEarning,
            TimelineSource source = TimelineSource.GameAction, string recordingId = null)
        {
            return new TimelineEntry
            {
                UT = ut,
                Type = type,
                Source = source,
                DisplayText = text,
                RecordingId = recordingId,
                DisplayColor = Color.white,
            };
        }

        private static List<string> DrawnTexts(List<TimelineEntry> entries, Func<TimelineEntry, bool> visible,
            double currentUT, out int folded)
        {
            var indices = new List<int>();
            var counts = new List<int>();
            folded = TimelineWindowUI.CollapseRepeatedRows(entries, visible, currentUT, indices, counts);
            var texts = new List<string>();
            for (int r = 0; r < indices.Count; r++)
                texts.Add(TimelineWindowUI.FormatRepeatedRowText(entries[indices[r]].DisplayText, counts[r]));
            return texts;
        }

        [Fact]
        public void TourismObjectives_FromTheLedger_DrawAsTwoRowsWithAnX2Count()
        {
            // The C1 save's four rows: both tourists' suborbit objectives at one UT, both
            // orbit objectives at a later one, each paid once.
            var actions = new List<GameAction>
            {
                Objective(65117.581701419083, "1.0", 1),
                Objective(65117.581701419083, "0.0", 2),
                Objective(65474.68176000355, "1.1", 3),
                Objective(65474.68176000355, "0.1", 4),
            };

            List<TimelineEntry> entries = TimelineBuilder.Build(
                new List<Recording>(), actions, new List<Milestone>(), _ => true, Game.Modes.CAREER);
            Assert.Equal(4, entries.Count(e => e.Action != null
                && e.Action.Type == GameActionType.ContractParameterComplete));

            int folded;
            List<string> texts = DrawnTexts(entries, _ => true, 70000.0, out folded);

            Assert.Equal(2, folded);
            string expected = "Contract objective done: " + TourTitle + " +1950 funds (x2)";
            Assert.Equal(new List<string> { expected, expected }, texts);
        }

        [Fact]
        public void IdenticalRowsAtTheSameTime_FoldIntoOneRow_WithTheirCount()
        {
            var entries = new List<TimelineEntry>
            {
                Row(100, "A"), Row(100, "A"), Row(100, "A"), Row(100, "B"), Row(200, "A"),
            };
            int folded;
            List<string> texts = DrawnTexts(entries, _ => true, 1000, out folded);
            Assert.Equal(2, folded);
            Assert.Equal(new List<string> { "A (x3)", "B", "A" }, texts);
        }

        [Fact]
        public void RowsThatDifferInTimeTypeTextOrStyle_StaySeparate()
        {
            TimelineEntry anchor = Row(100, "A");
            Assert.False(TimelineWindowUI.IsRepeatedRow(anchor, Row(101.5, "A"), double.NaN));
            Assert.False(TimelineWindowUI.IsRepeatedRow(anchor, Row(100, "a"), double.NaN));
            Assert.False(TimelineWindowUI.IsRepeatedRow(anchor,
                Row(100, "A", type: TimelineEntryType.ContractComplete), double.NaN));
            Assert.False(TimelineWindowUI.IsRepeatedRow(anchor,
                Row(100, "A", source: TimelineSource.Legacy), double.NaN));

            TimelineEntry struck = Row(100, "A");
            struck.IsEffective = false;
            Assert.False(TimelineWindowUI.IsRepeatedRow(anchor, struck, double.NaN));

            TimelineEntry player = Row(100, "A");
            player.IsPlayerAction = true;
            Assert.False(TimelineWindowUI.IsRepeatedRow(anchor, player, double.NaN));

            TimelineEntry tinted = Row(100, "A");
            tinted.DisplayColor = Color.green;
            Assert.False(TimelineWindowUI.IsRepeatedRow(anchor, tinted, double.NaN));

            // Float noise inside one second is still the same time.
            Assert.True(TimelineWindowUI.IsRepeatedRow(anchor, Row(100.4, "A"), double.NaN));
            // An empty text never folds.
            Assert.False(TimelineWindowUI.IsRepeatedRow(Row(100, ""), Row(100, ""), double.NaN));
        }

        [Fact]
        public void RowsOnEitherSideOfNow_StaySeparate()
        {
            Assert.False(TimelineWindowUI.IsRepeatedRow(Row(100.0, "A"), Row(100.5, "A"), 100.2));
            Assert.True(TimelineWindowUI.IsRepeatedRow(Row(100.0, "A"), Row(100.5, "A"), 100.7));
        }

        [Fact]
        public void RecordingRows_FoldOnlyForTheSameRecording()
        {
            TimelineEntry a = Row(100, "Launch", TimelineEntryType.RecordingStart, TimelineSource.Recording, "r1");
            Assert.False(TimelineWindowUI.IsRepeatedRow(a,
                Row(100, "Launch", TimelineEntryType.RecordingStart, TimelineSource.Recording, "r2"), double.NaN));
            Assert.True(TimelineWindowUI.IsRepeatedRow(a,
                Row(100, "Launch", TimelineEntryType.RecordingStart, TimelineSource.Recording, "r1"), double.NaN));
        }

        [Fact]
        public void HiddenRows_NeitherCountNorBreakARun()
        {
            TimelineEntry hidden = Row(100, "H");
            var entries = new List<TimelineEntry> { Row(100, "A"), hidden, Row(100, "A") };
            int folded;
            List<string> texts = DrawnTexts(entries, e => !ReferenceEquals(e, hidden), 1000, out folded);
            Assert.Equal(1, folded);
            Assert.Equal(new List<string> { "A (x2)" }, texts);

            // A filtered-out twin is not counted.
            TimelineEntry hiddenTwin = Row(100, "A");
            entries = new List<TimelineEntry> { Row(100, "A"), hiddenTwin };
            texts = DrawnTexts(entries, e => !ReferenceEquals(e, hiddenTwin), 1000, out folded);
            Assert.Equal(0, folded);
            Assert.Equal(new List<string> { "A" }, texts);
        }

        [Fact]
        public void ScrollTarget_CountsDrawnRows_AndAFoldedRepeatScrollsToItsRow()
        {
            TimelineEntry repeatWithSubject = Row(100, "A");
            repeatWithSubject.CareerCategory = TimelineCareerCategory.Contracts;
            repeatWithSubject.CareerSubjectId = "c1";
            TimelineEntry later = Row(300, "C");
            later.CareerCategory = TimelineCareerCategory.Contracts;
            later.CareerSubjectId = "c2";
            var entries = new List<TimelineEntry>
            {
                Row(100, "A"), repeatWithSubject, Row(200, "B"), later,
            };

            Assert.Equal(0, TimelineWindowUI.FindScrollTargetRow(entries, _ => true,
                TimelineWindowUI.TimelineScrollTarget.ForCareerSubject(TimelineCareerCategory.Contracts, "c1"),
                1000));
            Assert.Equal(2, TimelineWindowUI.FindScrollTargetRow(entries, _ => true,
                TimelineWindowUI.TimelineScrollTarget.ForCareerSubject(TimelineCareerCategory.Contracts, "c2"),
                1000));
        }

        [Fact]
        public void FormatRepeatedRowText_AddsTheCountOnlyAboveOne()
        {
            Assert.Equal("Row", TimelineWindowUI.FormatRepeatedRowText("Row", 1));
            Assert.Equal("Row", TimelineWindowUI.FormatRepeatedRowText("Row", 0));
            Assert.Equal("Row (x2)", TimelineWindowUI.FormatRepeatedRowText("Row", 2));
            Assert.Equal("Row (x12)", TimelineWindowUI.FormatRepeatedRowText("Row", 12));
        }
    }
}
