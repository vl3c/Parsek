using System.IO;
using Parsek;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Pins the wording fixes of the GUI exposure audit's P-items (todo GUI-P3, P9, P11, P19):
    /// each text says what the control or the refusal actually is, and names no control that
    /// the state it describes does not draw.
    /// </summary>
    public class GuiWordingPItemsTests
    {
        [Fact]
        public void P19_CandidatesEmptyState_WithNearMisses_PointsAtTheListInsteadOfTheInstructions()
        {
            string withNearMisses = LogisticsWindowUI.CandidatesEmptyStateText(3);
            string withoutNearMisses = LogisticsWindowUI.CandidatesEmptyStateText(0);

            Assert.Contains("list below", withNearMisses);
            Assert.DoesNotContain("Fly a cargo run", withNearMisses);
            Assert.Contains("Fly a cargo run", withoutNearMisses);
            Assert.DoesNotContain("list below", withoutNearMisses);
        }

        [Fact]
        public void P11_MergeAndSealFailure_NamesNoSealControl()
        {
            string text = MergeDialog.MergeAndSealFailedMessage;

            Assert.Contains("could not be sealed", text);
            Assert.DoesNotContain("Timeline", text);
            Assert.DoesNotContain("seal it from", text);
        }

        [Fact]
        public void P11_MergeAndSealFailure_BothFailurePathsUseTheSharedMessage()
        {
            string source = SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(
                Path.Combine(RepoRoot(), "Source", "Parsek", "Rewind", "MergeDialog.Commit.cs")));

            Assert.DoesNotContain("seal it from the Timeline window", source);
            Assert.Equal(3, CountOccurrences(source, "MergeAndSealFailedMessage"));
        }

        [Fact]
        public void P9_RenameHovers_StateTheFolderNameRules()
        {
            // A mission may take a name already in use (its folder is numbered), so the
            // Missions tab title hover names only the refused characters.
            Assert.Contains("= { }", MissionsWindowUI.MissionHeaderRenameHoverOriginal);
            Assert.DoesNotContain("in use", MissionsWindowUI.MissionHeaderRenameHoverOriginal);

            // Only a mission's root folder takes a double-click rename (the mission rename,
            // which numbers a folder whose name is taken rather than refusing it), so its
            // hover names the one refused shape; every other folder's hover offers no rename
            // (owner ruling 2026-12-09, the manual folders removed).
            Assert.Contains("double-click to rename the mission (a name with = { } is refused)",
                RecordingsTableUI.GroupHeaderTooltipRenamable);
            Assert.DoesNotContain("in use", RecordingsTableUI.GroupHeaderTooltipRenamable);
            Assert.DoesNotContain("rename", RecordingsTableUI.GroupHeaderTooltipFixed);
            // Both are consts picked at draw time, so the literal-tooltip scan cannot see
            // them: budget them here against the Recordings window's one-line strip.
            int budget = TooltipEchoBudgetTests.BudgetChars(RecordingsTableUI.DefaultWindowWidth, 1);
            Assert.True(RecordingsTableUI.GroupHeaderTooltipRenamable.Length <= budget);
            Assert.True(RecordingsTableUI.GroupHeaderTooltipFixed.Length <= budget);
        }

        [Fact]
        public void P9_RuleText_MatchesTheCharactersTheStoreRefuses()
        {
            Assert.True(RecordingGroupStore.IsInvalidGroupName("a=b"));
            Assert.True(RecordingGroupStore.IsInvalidGroupName("a{b"));
            Assert.True(RecordingGroupStore.IsInvalidGroupName("a}b"));
            Assert.False(RecordingGroupStore.IsInvalidGroupName("Mun Lander 2"));
        }

        [Fact]
        public void P3_WindowedIntervalField_ReasonNamesTheStepperNotATypedInterval()
        {
            string reason = LogisticsWindowUI.WindowedIntervalFieldDisabledReason;

            Assert.Contains("launch windows", reason);
            Assert.Contains("-/+", reason);
            Assert.Contains("Nth window", reason);
        }

        private static int CountOccurrences(string text, string token)
        {
            int count = 0;
            int at = 0;
            while ((at = text.IndexOf(token, at, System.StringComparison.Ordinal)) >= 0)
            {
                count++;
                at += token.Length;
            }
            return count;
        }

        private static string RepoRoot()
        {
            return Path.GetFullPath(Path.Combine(
                System.AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", ".."));
        }
    }
}
