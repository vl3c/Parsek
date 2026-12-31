using System;
using System.Collections.Generic;
using System.IO;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The Rewatch gate's save folder size (todo LIST-WINDOW-HITCH-EVERY-5-S): a drawn button
    /// reads it in steps of a frame each, a start in one go.
    /// </summary>
    [Collection("Sequential")]
    public class RewatchDiskFactsTests : IDisposable
    {
        private const string Folder = "career";
        private readonly string root;
        private readonly List<string> logLines = new List<string>();
        private double clockMs;

        public RewatchDiskFactsTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = l => logLines.Add(l);
            root = Path.Combine(Path.GetTempPath(), "parsek_diskfacts_" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Write("persistent.sfs", 1000);
            Write("Parsek/Recordings/a.prec", 200);
            Write("Parsek/Recordings/b.prec", 30);
            Write("Backup/old.sfs", 4);
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            try { Directory.Delete(root, true); } catch (Exception) { }
        }

        private void Write(string relative, int bytes)
        {
            string path = Path.Combine(Path.Combine(root, Folder), relative);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllBytes(path, new byte[bytes]);
        }

        // Every read of the clock is one step's whole budget later, so a step reads one thing.
        private RewatchDiskFacts OneThingAStep()
            => new RewatchDiskFacts(f => Path.Combine(root, f), () => clockMs += RewatchDiskFacts.StepBudgetMs);

        // Steps until the size stands still for the refresh time; the number of frames it took.
        private int StepToTheEnd(RewatchDiskFacts facts, float now, ref int frame)
        {
            int before = logLines.Count, first = frame;
            while (logLines.Count == before)
            {
                Assert.True(frame - first < 100, "the read never ended");
                facts.Step(Folder, now, ++frame);
            }
            return frame - first;
        }

        [Fact]
        public void AButtonReadsTheFolderInSteps_OneAFrame()
        {
            RewatchDiskFacts facts = OneThingAStep();
            facts.Step(Folder, 0f, 1);
            // The first frame reads folder names only, and however many buttons ask, no more than that.
            for (int button = 0; button < 50; button++)
                facts.Step(Folder, 0f, 1);
            Assert.Equal(0, facts.FolderBytes);
            Assert.Empty(logLines);

            facts.Step(Folder, 0f, 2);
            facts.Step(Folder, 0f, 3);
            Assert.Equal(1000, facts.FolderBytes);

            int frame = 3;
            // Two lists of names for each of four folders, four files, and one step finds nothing left.
            Assert.Equal(10, StepToTheEnd(facts, 0f, ref frame));
            Assert.Equal(1234, facts.FolderBytes);
            Assert.True(facts.FreeBytes > 0);
            Assert.Contains(logLines, l => l.Contains("[Rewatch]") && l.Contains("files=4 bytes=1234")
                && l.Contains("steps=13") && l.Contains("stepMsMax=1.00"));
        }

        [Fact]
        public void TheLastWholeSizeStands_WhileTheNextIsRead()
        {
            RewatchDiskFacts facts = OneThingAStep();
            int frame = 0;
            StepToTheEnd(facts, 0f, ref frame);
            ParsekLog.ResetRateLimits();
            Write("quicksave.sfs", 5000);

            facts.Step(Folder, RewatchDiskFacts.RefreshSeconds - 0.1f, ++frame);
            facts.Step(Folder, RewatchDiskFacts.RefreshSeconds - 0.1f, ++frame);
            Assert.Equal(1234, facts.FolderBytes);

            facts.Step(Folder, RewatchDiskFacts.RefreshSeconds, ++frame);
            Assert.Equal(1234, facts.FolderBytes);
            StepToTheEnd(facts, RewatchDiskFacts.RefreshSeconds, ref frame);
            Assert.Equal(6234, facts.FolderBytes);
        }

        [Fact]
        public void AFileReplacedBetweenTwoSteps_IsLeftOut()
        {
            RewatchDiskFacts facts = OneThingAStep();
            facts.Step(Folder, 0f, 1);
            facts.Step(Folder, 0f, 2);
            File.Delete(Path.Combine(Path.Combine(root, Folder), "persistent.sfs"));
            int frame = 2;
            StepToTheEnd(facts, 0f, ref frame);
            Assert.Equal(234, facts.FolderBytes);
        }

        [Fact]
        public void AStartReadsTheWholeFolderNow_WhenNoWholeSizeIsKnown()
        {
            RewatchDiskFacts facts = OneThingAStep();
            facts.Step(Folder, 0f, 1);
            facts.ForStart(Folder, 1f);
            Assert.Equal(1234, facts.FolderBytes);
            Assert.Contains(logLines, l => l.Contains("in one go") && l.Contains("steps=1 "));
        }

        // catches: a pressed Rewatch adding up the whole folder in one frame though the window's buttons did it seconds ago.
        [Fact]
        public void AStartGoesByTheSizeTheButtonsRead_WhileItIsYoungerThanAMinute()
        {
            clockMs = 0;
            RewatchDiskFacts facts = OneThingAStep();
            int frame = 0;
            StepToTheEnd(facts, 0f, ref frame);
            Write("quicksave.sfs", 5000);
            // The next read has begun; it does not count as whole, and the start does not end it.
            facts.Step(Folder, RewatchDiskFacts.RefreshSeconds, ++frame);
            double before = clockMs;
            facts.ForStart(Folder, RewatchDiskFacts.StartSeconds - 0.1f);
            Assert.Equal(before, clockMs);
            Assert.Equal(1234, facts.FolderBytes);
            Assert.True(facts.FreeBytes > 0);
            Assert.Contains(logLines, l => l.Contains("size known at the start: bytes=1234") && l.Contains("age=59.9s"));
            Assert.DoesNotContain(logLines, l => l.Contains("in one go"));

            facts.ForStart(Folder, RewatchDiskFacts.StartSeconds);
            Assert.Equal(6234, facts.FolderBytes);
            Assert.Contains(logLines, l => l.Contains("in one go"));
        }

        [Fact]
        public void AnotherSaveStartsOver_AndAMissingOneIsEmpty()
        {
            RewatchDiskFacts facts = OneThingAStep();
            facts.ForStart(Folder, 0f);
            facts.Step("none", 0f, 1);
            Assert.Equal(0, facts.FolderBytes);
            facts.ForStart("none", 0f);
            Assert.Equal(0, facts.FolderBytes);
        }

        // The press asks before its message is up, so it must not stand on the whole folder either.
        [Fact]
        public void TheButtonsAndThePressAskInSteps_AndOnlyTheStartMayReadAllAtOnce()
        {
            string code = SourceScanText.ReadCode(Path.GetFullPath(Path.Combine(
                AppContext.BaseDirectory, "..", "..", "..", "..", "Parsek", "Controllers", "RewatchSession.cs")));
            Assert.Contains("treeId => EvaluateEntryForTree(treeId, out Recording _, isStart: false), IsWatchingMission", code);
            Assert.Contains("EntryVerdictForTesting(treeId) : EvaluateEntryForTree(treeId, out Recording _, isStart: false);", code);
            Assert.Contains("RewatchEntryVerdict verdict = EvaluateEntryForTree(treeId, out root, isStart: true);", code);
        }
    }
}
