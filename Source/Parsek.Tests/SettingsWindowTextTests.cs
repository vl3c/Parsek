using System;
using System.Collections.Generic;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Pins the Settings window's labels and hover texts that the literal-tooltip scan in
    /// <see cref="TooltipEchoBudgetTests"/> cannot see (texts chosen by a method or a
    /// conditional), plus the pure layout and persistence-timing helpers behind the
    /// pressed-toggle option rows and the ghost-audio slider.
    /// </summary>
    public class SettingsWindowTextTests
    {
        private static int SettingsStripBudget =>
            TooltipEchoBudgetTests.BudgetChars(280f, TooltipEchoBox.DoubleLine);

        public static IEnumerable<object[]> HoverTexts()
        {
            yield return new object[] { nameof(SettingsWindowUI.BasicModeTooltip), SettingsWindowUI.BasicModeTooltip };
            yield return new object[] { nameof(SettingsWindowUI.AdvancedModeTooltip), SettingsWindowUI.AdvancedModeTooltip };
            yield return new object[] { nameof(SettingsWindowUI.AutoLaunchTooltip), SettingsWindowUI.AutoLaunchTooltip };
            yield return new object[] { nameof(SettingsWindowUI.VerboseLoggingTooltip), SettingsWindowUI.VerboseLoggingTooltip };
            yield return new object[] { nameof(SettingsWindowUI.ReadableMirrorsTooltip), SettingsWindowUI.ReadableMirrorsTooltip };
            yield return new object[] { nameof(RaceSettingsText.SyncHover), RaceSettingsText.SyncHover };
            yield return new object[] { nameof(RaceSettingsText.ChangeFolderHover), RaceSettingsText.ChangeFolderHover };
            yield return new object[] { nameof(RaceSettingsText.ChangePlayerHover), RaceSettingsText.ChangePlayerHover };
            yield return new object[] { nameof(RaceSettingsText.SetFolderFirst), RaceSettingsText.SetFolderFirst };
            foreach (string freeze in new[] { RaceFreeze.ReasonRewatch, RaceFreeze.ReasonReturnPoint, RaceFreeze.ReasonInert })
                yield return new object[] { freeze, RaceSettingsText.WhyBlocked(freeze) };
            yield return new object[] { "a long path", RaceSetupText.EndOfPath("C:\\" + new string('a', 200), SettingsRaceSection.HoverMost) };
            yield return new object[] { nameof(SettingsWindowPresentation.DefaultsButtonTooltip), SettingsWindowPresentation.DefaultsButtonTooltip };
        }

        // catches: a hover text reached through a method or a ternary (invisible to the
        // literal GUIContent scan) growing past the 280 px window's two-line strip.
        [Theory]
        [MemberData(nameof(HoverTexts))]
        public void HoverText_FitsTheSettingsStrip(string name, string text)
        {
            Assert.False(string.IsNullOrEmpty(text), name);
            Assert.DoesNotContain("\n", text);
            Assert.True(text.Length <= SettingsStripBudget,
                $"{name} is {text.Length} chars, over the {SettingsStripBudget}-char Settings strip: \"{text}\"");
        }

        // catches: the Multiplayer section telling a player of a running game to start over, join or
        // create one, or showing a reason's token.
        [Fact]
        public void RaceSection_EveryReasonReadsForARunningGame()
        {
            Assert.Equal(RaceSettingsText.NotChecked, RaceSettingsText.Status(true, null));
            Assert.Equal(RaceSettingsText.Reached, RaceSettingsText.Status(true, RaceStatus.FolderOk));
            // Without a folder the line also says why Change player is grey.
            Assert.Contains("cannot change your name or color", RaceSettingsText.Status(false, null));
            Assert.Null(RaceSettingsText.WhyBlocked(RaceFreeze.ReasonNone));
            Assert.Equal(RewatchHooks.NotWhileRewatchingText, RaceSettingsText.ForReason("race-frozen rewatch"));
            Assert.Equal(RaceSettingsText.PutBackFirst, RaceSettingsText.ForReason("race-frozen return-point"));
            foreach (string reason in new[]
                     {
                         "other-race", "own-files-unreadable race.cfg", "local-not-written io:IOException", "local-format-newer", "folder-path-unsafe",
                         "folder-characters", "folder-path-too-long", "folder-missing", "folder-not-writable x", "folder-unreadable x",
                         "folder-no-race", "folder-has-players", "race-unreadable x", "race-format-newer", "folder-not-written x",
                         "file-not-readable x", "display-name-empty", "display-name-taken", "look-taken", "look-invalid",
                     })
            {
                string line = RaceSettingsText.Status(true, reason);
                Assert.DoesNotContain(reason.Split(' ')[0], line);
                Assert.DoesNotContain("did not work", line);
                Assert.DoesNotContain("join", line);
                Assert.DoesNotContain("start over", line);
            }
        }

        // catches: the line beside Sync now calling a pause "up to date", or showing a reason's token.
        [Fact]
        public void SyncLine_SaysWhatIsGoingOn()
        {
            var now = new DateTime(2026, 12, 23, 20, 0, 0, DateTimeKind.Utc);
            RaceSyncReport done = new RaceSyncReport { LookedAt = now.AddMinutes(-3), Outcome = SyncOutcome.Unchanged, Share = ShareState.UpToDate };
            Func<RaceSyncReport, string> line = r => RaceSettingsText.Sync(r, now);
            Assert.Equal("Synced 3 minutes ago.", line(done));
            Assert.Equal("The folder was not looked at yet.", line(new RaceSyncReport()));

            RaceSyncReport other = done;
            other.FilesDone = 120;
            other.FilesTotal = 900;
            Assert.Equal("Receiving: 120 of 900 files are here.", line(other));
            other.Share = ShareState.Sending;
            Assert.Equal("Sending your flights.", line(other));
            other.Share = ShareState.Offline;
            other.WaitsFor = RaceReadReasons.Offline;
            Assert.Contains("when it is back", line(other));
            other.InFlight = true;
            Assert.Equal("Syncing goes on after this flight.", line(other));
            other.ToSend = 1;
            Assert.Equal("What you flew goes out after this flight.", line(other));
            other.Freeze = RaceFreeze.ReasonRewatch;
            Assert.Equal(RewatchHooks.NotWhileRewatchingText, line(other));

            other = done;
            other.Outcome = SyncOutcome.Asking;
            other.Share = ShareState.NoFolder;
            Assert.Equal("Looking at the folder.", line(other));
            other.Outcome = SyncOutcome.Unchanged;
            Assert.Equal("Syncing begins in the next scene.", line(other));
            other = done;
            other.ImportHold = RaceSync.HoldNotMerged;
            Assert.Contains("merge or discard your flight", line(other));
            other.ImportHold = RaceSync.OwnFlightPrefix + "files-dirty";
            Assert.Equal("What you flew goes out once the game was saved.", line(other));
            other.ImportHold = RaceSync.OwnFlightPrefix + "withdrawal";
            Assert.Contains("tries again every minute", line(other));
            other.ImportHold = null;
            other.IsArriving = true;
            other.NeverOut = 1;
            Assert.StartsWith("Something the others shared", line(other));
            other.IsArriving = false;
            Assert.StartsWith("1 of your missions cannot be shared", line(other));
        }

        [Fact]
        public void SyncLine_EveryReasonIsASentence()
        {
            var seen = new HashSet<string>();
            foreach (string reason in new[]
                     {
                         RaceSync.ReasonOtherRace, RaceSync.ReasonNoRace, RaceSync.ReasonNoRaceFile, RivalImport.ReasonNoSeat, RaceSync.ReasonFirstImport,
                         RaceSync.ReasonOwnHistory, RaceSync.ReasonClockUnsure, RaceSync.SharedNewerPrefix + "s-000012.cfg", RaceSync.ConflictPrefix + "s-000012.cfg", RaceSync.ReasonWithdrawal,
                         RaceSync.ReasonTwoComputers, RaceSync.SaveCopyPrefix + "Race 1", RaceExportSource.ReasonReFly, RaceSync.SharedRacePrefix + "io:IOException",
                     })
            {
                string line = RaceSettingsText.Sync(new RaceSyncReport { LookedAt = DateTime.UtcNow, Share = ShareState.Held, WaitsFor = reason }, DateTime.UtcNow);
                Assert.EndsWith(".", line);
                Assert.DoesNotContain(reason, line);
                Assert.True(seen.Add(line), reason + " reads as another one: " + line);
            }
            foreach (string reason in new[] { RaceSync.SharedListPrefix + "x", RaceSync.ReasonNoAnswer, RaceSync.CopyPrefix + "x", RaceSync.ReasonOwnFiles,
                         RaceSync.OwnIndexPrefix + "x", RaceSync.OwnMirrorPrefix + "x", RaceSync.SharedTreePrefix + "x", RaceSync.WritePrefix + "x", RaceSync.ReasonNotAsked })
                Assert.Contains("tries again every minute", RaceSettingsText.Sync(
                    new RaceSyncReport { LookedAt = DateTime.UtcNow, Share = ShareState.Held, WaitsFor = reason }, DateTime.UtcNow));
        }

        // catches: the Advanced hover naming nothing the player gets by it (where ghosts are
        // switched off is the question it answers; owner, 2026-12-29).
        [Fact]
        public void AdvancedModeTooltip_NamesWhatAdvancedAdds()
        {
            Assert.Equal("Adds loops and the Recordings tab (ghosts on/off).",
                SettingsWindowUI.AdvancedModeTooltip);
        }

        // The name the main window's launcher for each surface carries, or null for a
        // surface that is not a main-window launcher.
        private static string LauncherName(UiSurface surface)
        {
            switch (surface)
            {
                case UiSurface.MainButtonTimeline: return "Timeline";
                case UiSurface.MainButtonRecordings: return "Missions";
                case UiSurface.MainButtonLogistics: return "Logistics";
                case UiSurface.MainButtonKerbals: return "Kerbals";
                case UiSurface.MainButtonSettings: return "Settings";
                // In both modes, and only while a ghost is near: not one of the fixed windows.
                case UiSurface.MainButtonSpawnControl: return null;
                default:
                    Assert.False(surface.ToString().StartsWith("MainButton", StringComparison.Ordinal),
                        $"{surface} is a new main-window launcher: name it here so the Basic hover is checked against it");
                    return null;
            }
        }

        // catches: the Basic hover drifting from the real Basic launcher set again (it left
        // out Kerbals, shown in Basic since the 2026-09-22 re-ruling). Derived from
        // UiSurfaceVisibility, so the next launcher moved in or out of Basic reds here.
        [Fact]
        public void BasicModeTooltip_NamesExactlyTheLaunchersBasicShows()
        {
            string tip = SettingsWindowUI.UiComplexityModeTooltip(UiComplexityMode.Basic);
            Assert.Equal(SettingsWindowUI.BasicModeTooltip, tip);

            int shown = 0;
            foreach (UiSurface surface in Enum.GetValues(typeof(UiSurface)))
            {
                string name = LauncherName(surface);
                if (name == null) continue;
                if (UiSurfaceVisibility.IsVisible(surface, UiComplexityMode.Basic))
                {
                    shown++;
                    Assert.Contains(name, tip);
                }
                else
                {
                    Assert.DoesNotContain(name, tip);
                }
            }
            Assert.Equal(5, shown);
            Assert.Equal(SettingsWindowUI.AdvancedModeTooltip,
                SettingsWindowUI.UiComplexityModeTooltip(UiComplexityMode.Advanced));
        }

        [Fact]
        public void VerboseLogging_LabelAndHover()
        {
            Assert.Equal(" Verbose logging", SettingsWindowUI.VerboseLoggingLabel);
            Assert.DoesNotContain("development", SettingsWindowUI.VerboseLoggingLabel);
            Assert.Equal("Detailed Parsek lines in KSP.log. Keep on if you report bugs.",
                SettingsWindowUI.VerboseLoggingTooltip);
        }

        // catches: the mirrors toggle going back to a "Warning" label now that it is OFF by
        // default, and its hover losing either half (what the files are for, and the cost).
        [Fact]
        public void ReadableMirrors_LabelAndHover()
        {
            Assert.DoesNotContain("Warning", SettingsWindowUI.ReadableMirrorsLabel);
            Assert.Contains(".txt", SettingsWindowUI.ReadableMirrorsLabel);
            Assert.Contains("bug reports", SettingsWindowUI.ReadableMirrorsTooltip);
            Assert.Contains("disk", SettingsWindowUI.ReadableMirrorsTooltip);
        }

        // catches: the Defaults tooltip losing the one scoping claim that makes the button
        // honest: uiComplexityMode is drawn in the same window and deliberately NOT reset.
        [Fact]
        public void DefaultsButtonTooltip_ClaimsAdvancedOnlySettingsAndExemptsTheMode()
        {
            Assert.Contains("Advanced-only", SettingsWindowPresentation.DefaultsButtonTooltip);
            Assert.Contains("except the interface mode", SettingsWindowPresentation.DefaultsButtonTooltip);
        }

        // catches: option cells of different widths (the old selected-is-a-box look resized
        // both buttons on every switch) or a row that no longer spans the window.
        [Theory]
        [InlineData(280f, 2)]
        [InlineData(280f, 3)]
        [InlineData(400f, 2)]
        [InlineData(400f, 3)]
        public void OptionCellWidth_EqualCellsSpanTheWindow(float windowWidth, int cells)
        {
            float w = SettingsWindowPresentation.OptionCellWidth(windowWidth, cells);
            float spent = w * cells
                + SettingsWindowPresentation.OptionToggleMarginPx * (cells + 1)
                + 22f;
            Assert.Equal((double)windowWidth, (double)spent, 3);
        }

        [Fact]
        public void OptionCellWidth_FloorsNarrowWindowsAndBadCellCounts()
        {
            Assert.Equal(30.0, (double)SettingsWindowPresentation.OptionCellWidth(50f, 3), 3);
            Assert.Equal(
                (double)SettingsWindowPresentation.OptionCellWidth(280f, 1),
                (double)SettingsWindowPresentation.OptionCellWidth(280f, 0), 3);
        }

        // catches: the ghost-audio slider writing settings.cfg every frame of a drag, or a
        // finished drag never being written.
        [Theory]
        [InlineData(false, 0, false)]
        [InlineData(false, 17, false)]
        [InlineData(true, 17, false)]
        [InlineData(true, 0, true)]
        public void ShouldFlushGhostAudioVolume_OnlyAfterTheDragEnds(bool pending, int hotControl, bool expected)
        {
            Assert.Equal(expected, SettingsWindowPresentation.ShouldFlushGhostAudioVolume(pending, hotControl));
        }
    }
}
