using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The pause menu during an ordinary far watch (owner request 2026-12-03): only Save stays
    /// greyed; Load, Revert and the exits end the watch first, then run stock's own button.
    /// </summary>
    public class FarWatchPauseMenuTests
    {
        private static readonly string[] Labels =
            { "Revert Flight", "Load Game", "Save Game", "Save", "Space Center", "Tracking Station", "Quit", "Main Menu" };

        [Theory]
        // labelIndex, farWatchHolds -> action (no rewatch)
        [InlineData(0, true, (int)PauseMenuButtonAction.EndFarWatchThenStock)] // Revert
        [InlineData(1, true, (int)PauseMenuButtonAction.EndFarWatchThenStock)] // Load
        [InlineData(2, true, (int)PauseMenuButtonAction.BlockedByFarWatch)]    // Save
        [InlineData(3, true, (int)PauseMenuButtonAction.BlockedByFarWatch)]    // Save (alternate)
        [InlineData(4, true, (int)PauseMenuButtonAction.EndFarWatchThenStock)] // Space Center
        [InlineData(5, true, (int)PauseMenuButtonAction.EndFarWatchThenStock)] // Tracking Station
        [InlineData(6, true, (int)PauseMenuButtonAction.EndFarWatchThenStock)] // Quit
        [InlineData(7, true, (int)PauseMenuButtonAction.EndFarWatchThenStock)] // Main Menu
        [InlineData(2, false, (int)PauseMenuButtonAction.Stock)]               // Save, no far watch
        [InlineData(4, false, (int)PauseMenuButtonAction.Stock)]               // Space Center, no far watch
        public void OrdinaryFarWatch_OnlySaveStaysGreyed(int labelIndex, bool farHolds, int expected)
        {
            string text = Labels[labelIndex];
            bool menuExit = FarWatchPauseMenuPatch.IsMainMenuExitLabel(text, Labels);
            bool rewatchExit = FarWatchPauseMenuPatch.IsRewatchExitLabel(text, Labels);
            bool save = FarWatchPauseMenuButtons.IsSaveLabelIndex(FarWatchPauseMenuButtons.IndexOfLabel(text, Labels));
            Assert.Equal((PauseMenuButtonAction)expected, FarWatchPauseMenuPatch.DecideButton(
                menuExit, rewatchExit, rewatchMainMenuOpen: false, rewatchInVisit: false,
                rewatchRunning: false, farWatchHoldsExits: farHolds, isSave: save));
        }

        [Fact]
        public void Rewatch_KeepsSaveLoadRevertGreyed()
        {
            for (int i = 0; i < 4; i++)
            {
                bool save = FarWatchPauseMenuButtons.IsSaveLabelIndex(i);
                Assert.Equal(PauseMenuButtonAction.BlockedByRewatch, FarWatchPauseMenuPatch.DecideButton(
                    false, false, false, true, true, true, save));
            }
        }

        [Fact]
        public void IndexOfLabel_FindsStockColoredLabelAndMissesOthers()
        {
            Assert.Equal(4, FarWatchPauseMenuButtons.IndexOfLabel("<color=orange>Space Center</color>", Labels));
            Assert.Equal(7, FarWatchPauseMenuButtons.IndexOfLabel("Main Menu", Labels));
            Assert.Equal(-1, FarWatchPauseMenuButtons.IndexOfLabel("Resume", Labels));
            Assert.Equal(-1, FarWatchPauseMenuButtons.IndexOfLabel(null, Labels));
        }

        [Fact]
        public void IsSaveLabelIndex_OnlyTheTwoSaveKeys()
        {
            Assert.Equal("#autoLOC_360569", FarWatchPauseMenuPatch.BlockedLabelKeys[2]);
            Assert.Equal("#autoLOC_8004249", FarWatchPauseMenuPatch.BlockedLabelKeys[3]);
            for (int i = -1; i < FarWatchPauseMenuPatch.BlockedLabelKeys.Length; i++)
                Assert.Equal(i == 2 || i == 3, FarWatchPauseMenuButtons.IsSaveLabelIndex(i));
        }

        [Theory]
        [InlineData(false, true, 0.0, (int)PauseMenuReplayStep.None)]
        [InlineData(false, false, 0.0, (int)PauseMenuReplayStep.None)]
        [InlineData(true, true, 5.0, (int)PauseMenuReplayStep.Wait)]
        [InlineData(true, false, 5.0, (int)PauseMenuReplayStep.Run)]
        [InlineData(true, false, 99.0, (int)PauseMenuReplayStep.Run)]
        [InlineData(true, true, 61.0, (int)PauseMenuReplayStep.Drop)]
        public void DecideReplay_RunsOnceTheExitsAreFree(bool pending, bool holds, double elapsed, int expected)
        {
            Assert.Equal((PauseMenuReplayStep)expected, FarWatchPauseMenuButtons.DecideReplay(
                pending, holds, elapsed, FarWatchController.PauseMenuReplayTimeoutSeconds));
        }
    }
}
