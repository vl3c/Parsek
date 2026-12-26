using System;
using System.Collections.Generic;
using System.IO;
using Xunit;
using C = Parsek.Tests.RecordingsTableClickHandlerCharacterizationTests;

namespace Parsek.Tests
{
    /// <summary>
    /// The Mission Rewatch edit lock (docs/dev/design-mission-rewatch.md 12 item 11): while a
    /// rewatch runs, every Parsek-window control that writes per-save state is greyed with
    /// "Not available while rewatching", and the mutation path behind it refuses and logs,
    /// because a rewatch puts the save folder back when it ends and the edit would be lost.
    /// </summary>
    [Collection("Sequential")]
    public class RewatchEditLockTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();
        private readonly Func<bool> priorIsRunning;
        private bool rewatching;

        public RewatchEditLockTests()
        {
            priorIsRunning = RewatchHooks.IsRunning;
            RewatchHooks.IsRunning = () => rewatching;
            C.ResetAll();
            MissionStructureListBuilder.SuppressLogging = true;
            MissionCompositionBuilder.SuppressLogging = true;
            DockEventGraph.SuppressLogging = true;
            VesselNameStore.ResetForTesting();
            VesselNameStore.NowUtProviderForTesting = () => 1000.0;
            DisplayNames.ResetSubscribersForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.ResetRateLimitsForTesting();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose()
        {
            RewatchHooks.IsRunning = priorIsRunning;
            MissionStructureListBuilder.SuppressLogging = false;
            MissionCompositionBuilder.SuppressLogging = false;
            DockEventGraph.SuppressLogging = false;
            VesselNameStore.ResetForTesting();
            DisplayNames.ResetSubscribersForTesting();
            C.ResetAll();
            MissionStore.SuppressLogging = false;
            ParsekLog.ResetTestOverrides();
            ParsekLog.ResetRateLimitsForTesting();
            ParsekLog.SuppressLogging = true;
        }

        private bool LoggedRefusal(string control) => logLines.Exists(l =>
            l.Contains("[Rewatch]") && l.Contains("Edit refused control=" + control + ":")
            && l.Contains("a rewatch is running; the save is put back when it ends"));

        private bool LoggedCancel(string control) => logLines.Exists(l =>
            l.Contains("[Rewatch]") && l.Contains("Edit cancelled control=" + control + ":"));

        // ================================================================ pure helpers

        // catches: the greyed hover drifting from the one rewatch wording the other greyed
        // controls (Rewind, FF, Fly, Warp to) already show.
        [Fact]
        public void DisabledReason_IsTheSharedRewatchWording_OnlyWhileRewatching()
        {
            Assert.Equal("Not available while rewatching", RewatchEditLock.DisabledReason(true));
            Assert.Equal(RewatchHooks.NotWhileRewatchingText, RewatchEditLock.DisabledReason(true));
            Assert.Null(RewatchEditLock.DisabledReason(false));
        }

        // catches: a control with its own disabled reason (Loop on a route-bound row, Send on
        // a paused route) showing that reason instead of the rewatch while a rewatch runs.
        [Fact]
        public void ReasonFirst_TheRewatchWinsOverTheControlsOwnReason()
        {
            Assert.Equal(RewatchHooks.NotWhileRewatchingText,
                RewatchEditLock.ReasonFirst(true, "A supply route repeats this mission."));
            Assert.Equal(RewatchHooks.NotWhileRewatchingText, RewatchEditLock.ReasonFirst(true, null));
            Assert.Equal("A supply route repeats this mission.",
                RewatchEditLock.ReasonFirst(false, "A supply route repeats this mission."));
            Assert.Null(RewatchEditLock.ReasonFirst(false, null));
        }

        // catches: the refusal / cancel lines losing the control name or the "why" a log
        // reader needs, or printing a blank name.
        [Fact]
        public void FormatRefusalAndCancel_NameTheControlAndTheReason()
        {
            Assert.Equal("Edit refused control=recording-loop: a rewatch is running; the save is put back when it ends",
                RewatchEditLock.FormatRefusal("recording-loop"));
            Assert.Equal("Edit cancelled control=mission-rename: a rewatch is running; the save is put back when it ends",
                RewatchEditLock.FormatCancel("mission-rename"));
            Assert.StartsWith("Edit refused control=<unnamed>:", RewatchEditLock.FormatRefusal(null));
            Assert.StartsWith("Edit cancelled control=<unnamed>:", RewatchEditLock.FormatCancel(""));
        }

        // catches: the rename hover replacing a ship row's composed hover instead of adding
        // to it, or a hover over the strip's single-line budget.
        [Fact]
        public void RenameLockedHover_AppendsToTheRowHover_AndFitsTheStrip()
        {
            Assert.Equal(MissionPresentation.DetailFragmentSeparator, RewatchEditLock.HoverFragmentSeparator);
            Assert.Equal(RewatchEditLock.RenameLockedHover, RewatchEditLock.AppendRenameLockedHover(null));
            Assert.Equal("Probe - " + RewatchEditLock.RenameLockedHover,
                RewatchEditLock.AppendRenameLockedHover("Probe"));
            Assert.True(RewatchEditLock.RenameLockedHover.Length <= 100);
            Assert.True(RecordingsTableUI.GroupHeaderTooltipRenameLocked.Length <= 100);
        }

        // catches: a mission folder header still promising "double-click to rename" while a
        // rewatch refuses the rename, or a fixed folder (debris, crew) suddenly offering one.
        [Fact]
        public void GroupHeaderTooltip_SaysRenameIsOff_WhileRewatching()
        {
            Assert.Equal(RecordingsTableUI.GroupHeaderTooltipRenamable,
                RecordingsTableUI.GroupHeaderTooltip(true, false));
            Assert.Equal(RecordingsTableUI.GroupHeaderTooltipRenameLocked,
                RecordingsTableUI.GroupHeaderTooltip(true, true));
            Assert.Equal(RecordingsTableUI.GroupHeaderTooltipFixed,
                RecordingsTableUI.GroupHeaderTooltip(false, true));
            Assert.Equal(RecordingsTableUI.GroupHeaderTooltipFixed,
                RecordingsTableUI.GroupHeaderTooltip(false, false));
        }

        // catches: the Timeline's Seal staying live in a rewatch (its seal would be lost at
        // the restore), or the rewatch also greying Fly, which already carries its own block.
        [Fact]
        public void TimelineSeal_GreysWhileRewatching_FlyKeepsItsOwnState()
        {
            var live = TimelineWindowUI.BuildFlySealButtonDescriptor(true, true, null, rewatching: false);
            Assert.True(live.SealEnabled);
            Assert.Equal("Close this flight for good: it can no longer be flown again. The recording stays.", live.SealTooltip);

            var locked = TimelineWindowUI.BuildFlySealButtonDescriptor(true, true, null, rewatching: true);
            Assert.False(locked.SealEnabled);
            Assert.Equal(RewatchHooks.NotWhileRewatchingText, locked.SealTooltip);
            Assert.Equal(live.FlyEnabled, locked.FlyEnabled);
            Assert.Equal(live.FlyTooltip, locked.FlyTooltip);

            var unresolved = TimelineWindowUI.BuildFlySealButtonDescriptor(false, false, "gone", rewatching: true);
            Assert.False(unresolved.SealEnabled);
            Assert.Equal(RewatchHooks.NotWhileRewatchingText, unresolved.SealTooltip);
        }

        // ================================================================ the guard

        // catches: the guard reading anything but the session's running state, or logging a
        // refusal when nothing was refused.
        [Fact]
        public void RefuseEdit_FollowsTheRewatchHook_AndLogsOnlyARefusal()
        {
            rewatching = false;
            Assert.False(RewatchEditLock.IsLocked);
            Assert.False(RewatchEditLock.RefuseEdit("recording-loop"));
            Assert.DoesNotContain(logLines, l => l.Contains("[Rewatch]"));

            rewatching = true;
            Assert.True(RewatchEditLock.IsLocked);
            Assert.True(RewatchEditLock.RefuseEdit("recording-loop"));
            Assert.True(LoggedRefusal("recording-loop"));

            RewatchHooks.IsRunning = null;
            Assert.False(RewatchEditLock.IsLocked);
        }

        // ================================================================ handlers write nothing

        // catches: a Recordings-tab row checkbox handler writing while a rewatch runs (a click
        // landing on a control greyed a frame late, or a seam / test calling the handler).
        [Fact]
        public void RecordingRowHandlers_WriteNothingWhileRewatching()
        {
            Recording rec = C.MakeLoopable("r1", "Kerbal X");
            C.Commit(rec);
            RecordingsTableUI table = C.MakeTable();
            logLines.Clear();
            rewatching = true;

            RecordingsTableUI.ApplyRecordingPlaybackEnabledToggle(rec, false);
            table.ApplyRecordingLoopToggle(rec, 0, true, false);
            table.ApplyRecordingArchiveToggle(rec, true);

            Assert.True(rec.PlaybackEnabled);
            Assert.False(rec.LoopPlayback);
            Assert.False(rec.Hidden);
            Assert.True(LoggedRefusal("recording-enable"));
            Assert.True(LoggedRefusal("recording-loop"));
            Assert.True(LoggedRefusal("recording-archive"));
        }

        // catches: a folder checkbox handler writing every member while a rewatch runs.
        [Fact]
        public void GroupHandlers_WriteNothingWhileRewatching()
        {
            Recording a = C.MakeLoopable("a", "A");
            Recording b = C.MakeLoopable("b", "B");
            C.Commit(a, b);
            RecordingsTableUI table = C.MakeTable();
            var members = new HashSet<int> { 0, 1 };
            logLines.Clear();
            rewatching = true;

            RecordingsTableUI.ApplyGroupPlaybackEnabledToggle("G", members, C.Committed, false);
            RecordingsTableUI.ApplyGroupLoopToggle("G", true, false, C.Committed, members,
                new[] { 0, 1 }, new List<int>());
            table.ApplyGroupArchiveToggle("G", members, C.Committed, 2, true);

            foreach (Recording r in new[] { a, b })
            {
                Assert.True(r.PlaybackEnabled);
                Assert.False(r.LoopPlayback);
                Assert.False(r.Hidden);
            }
            Assert.True(LoggedRefusal("recordings-group-enable"));
            Assert.True(LoggedRefusal("recordings-group-loop"));
            Assert.True(LoggedRefusal("recordings-group-archive"));
        }

        // catches: an interval include checkbox (Missions detail rows, partner journeys)
        // editing the mission's excluded set while a rewatch runs.
        [Fact]
        public void IntervalInclusion_WritesNothingWhileRewatching()
        {
            var mission = new Mission("m1", "T", "Mun Run");
            rewatching = true;
            Assert.False(MissionsWindowUI.ApplyIntervalInclusion(mission, "leg1", false));
            Assert.Empty(mission.ExcludedIntervalKeys);
            Assert.True(LoggedRefusal("mission-interval-include"));

            rewatching = false;
            Assert.True(MissionsWindowUI.ApplyIntervalInclusion(mission, "leg1", false));
            Assert.Contains("leg1", mission.ExcludedIntervalKeys);
        }

        // catches: a recording rename typed before the rewatch started committing at the
        // click-away / Enter after it, and the Layout-pass cancel leaving the editor open.
        [Fact]
        public void RecordingRename_OpenWhenTheRewatchStarts_IsDroppedNotCommitted()
        {
            Recording rec = C.MakeRec("r1", "Kerbal X");
            rec.RecordedVesselGuid = "aaaa1111aaaa1111aaaa1111aaaa1111";
            C.Commit(rec);
            RecordingsTableUI table = C.MakeTable();

            Assert.True(table.TryBeginRecordingRenameForTesting("r1", "Relay One"));
            rewatching = true;
            table.CommitRecordingRenameForTesting();
            Assert.Equal("Kerbal X", rec.VesselName);
            Assert.Null(table.RenamingRecordingIdForTesting);
            Assert.True(LoggedRefusal("recording-rename"));
            Assert.Equal(0, VesselNameStore.DecisionCount);

            rewatching = false;
            Assert.True(table.TryBeginRecordingRenameForTesting("r1", "Relay One"));
            rewatching = true;
            table.CancelEditsForRewatch();
            Assert.Null(table.RenamingRecordingIdForTesting);
            Assert.True(LoggedCancel("recording-rename"));
            Assert.Equal("Kerbal X", rec.VesselName);
        }

        // catches: a mission title or ship row rename committed in a rewatch, the ship row
        // double-click still arming its editor, and the Missions Layout cancel missing one.
        [Fact]
        public void MissionAndShipRename_RefusedWhileRewatching()
        {
            Recording ship = new Recording
            {
                RecordingId = "ship", TreeId = "T", VesselName = "Kerbal X",
                ExplicitStartUT = 100, ExplicitEndUT = 400,
                RecordedVesselGuid = "aaaa1111aaaa1111aaaa1111aaaa1111", VesselPersistentId = 1,
                TerminalStateValue = TerminalState.Orbiting, StartBodyName = "Kerbin",
                LaunchSiteName = "Launch Pad",
            };
            var tree = new RecordingTree
            {
                Id = "T", TreeName = "Kerbal X", RootRecordingId = "ship",
                AutoGeneratedRootGroupName = "Kerbal X",
            };
            tree.AddOrReplaceRecording(ship);
            RecordingStore.AddCommittedTreeForTesting(tree);
            RecordingStore.AddRecordingWithTreeForTesting(ship);
            MissionStore.EnsureDefaultsForTrees(new[] { tree });
            Mission mission = MissionStore.FindOriginalMission("T");
            string before = mission.Name;
            var shipRow = new MissionVesselRow { OwnerHeadId = "ship", VesselName = "Kerbal X" };
            var ui = new MissionsWindowUI(null);

            // A title rename armed before the lock commits nothing after it.
            Assert.True(ui.TryBeginMissionRenameForTesting(mission.Id, "Mun Run"));
            rewatching = true;
            ui.CommitMissionRenameForTesting();
            Assert.Equal(before, mission.Name);
            Assert.Null(ui.RenamingMissionIdForTesting);
            Assert.True(LoggedRefusal("mission-rename"));

            // The ship row's double-click start is refused.
            Assert.False(ui.TryBeginVesselRenameForTesting(mission.Id + ":ship", "Relay One", new[] { shipRow }));
            Assert.Null(ui.RenamingVesselKeyForTesting);
            Assert.True(LoggedRefusal("mission-ship-rename"));

            // A ship rename armed before the lock commits nothing after it.
            rewatching = false;
            Assert.True(ui.TryBeginVesselRenameForTesting(mission.Id + ":ship", "Relay One", new[] { shipRow }));
            rewatching = true;
            ui.CommitVesselRenameForTesting();
            Assert.Equal("Kerbal X", ship.VesselName);
            Assert.Equal(0, VesselNameStore.DecisionCount);

            // The Layout-pass cancel drops each editor with one line. (Arming the ship editor
            // commits an open title editor first, so the two are armed one at a time.)
            rewatching = false;
            Assert.True(ui.TryBeginMissionRenameForTesting(mission.Id, "Mun Run"));
            rewatching = true;
            ui.CancelEditsForRewatch();
            Assert.Null(ui.RenamingMissionIdForTesting);
            Assert.True(LoggedCancel("mission-rename"));

            rewatching = false;
            Assert.True(ui.TryBeginVesselRenameForTesting(mission.Id + ":ship", "Relay One", new[] { shipRow }));
            rewatching = true;
            ui.CancelEditsForRewatch();
            Assert.Null(ui.RenamingVesselKeyForTesting);
            Assert.True(LoggedCancel("mission-ship-rename"));
            Assert.Equal(before, mission.Name);
            Assert.Equal("Kerbal X", ship.VesselName);
        }

        // ================================================================ source gate

        private static string ReadSource(string file)
        {
            string path = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                "..", "..", "..", "..", "..", "Source", "Parsek", "UI", file));
            return SourceScanText.StripCommentsAndMaskLiterals(SourceTextCache.ReadAllText(path));
        }

        private static string MethodBody(string src, string signature)
        {
            int at = src.IndexOf(signature, StringComparison.Ordinal);
            Assert.True(at >= 0, "method not found: " + signature);
            Assert.True(src.IndexOf(signature, at + 1, StringComparison.Ordinal) < 0,
                "more than one method matches: " + signature);
            int open = src.IndexOf('{', at);
            int depth = 0;
            for (int i = open; i < src.Length; i++)
            {
                if (src[i] == '{') depth++;
                else if (src[i] == '}' && --depth == 0)
                    return src.Substring(open, i - open + 1);
            }
            throw new InvalidOperationException("unbalanced braces after " + signature);
        }

        // Every draw method that draws a per-save edit control greys it through the lock, and
        // every commit / handler / dialog callback behind one refuses through it. Each row proves
        // only that its method reads the lock once: a method holding several locked controls
        // stays green if one of them loses its lock, and a new method is not covered at all,
        // so a new edit control needs its own row here (or a handler cell above).
        public static IEnumerable<object[]> GatedMethods()
        {
            // (file, signature, token the body must contain)
            string grey = "RewatchEditLock.";
            string refuse = "RewatchEditLock.RefuseEdit(";
            var rows = new List<object[]>
            {
                // Missions tab
                new object[] { "MissionsWindowUI.cs", "void DrawMissionsTabContent(", "CancelEditsForRewatch()" },
                new object[] { "MissionsWindowUI.cs", "bool ApplyIntervalInclusion(", refuse },
                new object[] { "MissionsWindowUI.Loop.cs", "void DrawMissionLoopToggle(", grey },
                new object[] { "MissionsWindowUI.Loop.cs", "void CommitMissionLoopToggle(", refuse },
                new object[] { "MissionsWindowUI.Loop.cs", "void DrawMissionLoopPeriodCell(", grey },
                new object[] { "MissionsWindowUI.Loop.cs", "void CommitMissionLoopPeriodEdit(", refuse },
                new object[] { "MissionsWindowUI.MissionRows.cs", "void DrawMissionTitleOrRename(", refuse },
                new object[] { "MissionsWindowUI.MissionRows.cs", "void CommitMissionRename(", refuse },
                new object[] { "MissionsWindowUI.VesselRows.cs", "void DrawVesselRowLine(", grey },
                new object[] { "MissionsWindowUI.VesselRows.cs", "void DrawCompositionRow(", grey },
                new object[] { "MissionsWindowUI.VesselRows.cs", "void DrawChapterHeaderRow(", grey },
                new object[] { "MissionsWindowUI.VesselRows.cs", "bool TryBeginVesselRowRename(", refuse },
                new object[] { "MissionsWindowUI.VesselRows.cs", "void CommitVesselRowRename(", refuse },
                new object[] { "MissionsWindowUI.ForeignDocks.cs", "bool DrawForeignDockLinkRow(", grey },
                // Recordings tab
                new object[] { "RecordingsTableUI.cs", "void HandleRecordingsDefocus(", "CancelEditsForRewatch()" },
                new object[] { "RecordingsTableUI.cs", "void CommitRecordingRename(", refuse },
                new object[] { "RecordingsTableUI.cs", "void CommitGroupRename(", refuse },
                new object[] { "RecordingsTableUI.TableRows.cs", "void DrawRecordingsTableHeader(", grey },
                new object[] { "RecordingsTableUI.TableRows.cs", "bool DrawRecordingRow(", grey },
                new object[] { "RecordingsTableUI.TableRows.cs", "void DrawRecordingNameCell(", refuse },
                new object[] { "RecordingsTableUI.TableRows.cs", "void DrawRecordingBlockHeaderRow(", grey },
                new object[] { "RecordingsTableUI.TableRows.cs", "void ApplyRecordingPlaybackEnabledToggle(", refuse },
                new object[] { "RecordingsTableUI.TableRows.cs", "void ApplyRecordingLoopToggle(", refuse },
                new object[] { "RecordingsTableUI.TableRows.cs", "void ApplyRecordingArchiveToggle(", refuse },
                new object[] { "RecordingsTableUI.GroupTree.cs", "void DrawGroupHeaderRow(", grey },
                new object[] { "RecordingsTableUI.GroupTree.cs", "void HandleGroupHeaderClick(", refuse },
                new object[] { "RecordingsTableUI.GroupTree.cs", "void ApplyGroupPlaybackEnabledToggle(", refuse },
                new object[] { "RecordingsTableUI.GroupTree.cs", "void ApplyGroupLoopToggle(", refuse },
                new object[] { "RecordingsTableUI.GroupTree.cs", "void ApplyGroupArchiveToggle(", refuse },
                new object[] { "RecordingsTableUI.LoopPeriod.cs", "void DrawLoopPeriodCell(", grey },
                new object[] { "RecordingsTableUI.LoopPeriod.cs", "void CommitLoopPeriodEdit(", refuse },
                new object[] { "RecordingsTableUI.UnfinishedFlights.cs", "void DrawVirtualUnfinishedFlightsHeaderRow(", grey },
                new object[] { "RecordingsTableUI.UnfinishedFlights.cs", "bool DrawStashSealUnfinishedFlightButtons(", grey },
                new object[] { "RecordingsTableUI.UnfinishedFlights.cs", "void HandleStashUnfinishedFlightClick(", refuse },
                new object[] { "RecordingsTableUI.UnfinishedFlights.cs", "void HandleSealUnfinishedFlightClick(", refuse },
                // Timeline
                new object[] { "TimelineWindowUI.cs", "void DrawTimelineFlySealButtons(Recording", refuse },
                // Logistics
                new object[] { "LogisticsWindowUI.cs", "void HandleLogisticsDefocus(", "CancelEditsForRewatch()" },
                new object[] { "LogisticsWindowUI.Actions.cs", "void ApplyPendingActions(", refuse },
                new object[] { "LogisticsWindowUI.Actions.cs", "void SpawnDeleteRouteConfirmation(", refuse },
                new object[] { "LogisticsWindowUI.Actions.cs", "void SpawnDeleteDormantRouteConfirmation(", refuse },
                new object[] { "LogisticsWindowUI.Actions.cs", "string HandleCreateRouteChoice(", refuse },
                new object[] { "LogisticsWindowUI.Actions.cs", "void ApplyConfirmedUpdateParts(", refuse },
                new object[] { "LogisticsWindowUI.Rows.cs", "void DrawRouteInteractCell(", grey },
                new object[] { "LogisticsWindowUI.Rows.cs", "void DrawIntervalCell(", grey },
                new object[] { "LogisticsWindowUI.Rows.cs", "void CommitIntervalEdit(", refuse },
                new object[] { "LogisticsWindowUI.Rows.cs", "void DrawCandidateInteractCell(", grey },
                new object[] { "LogisticsWindowUI.Detail.cs", "void DrawEndpointRescan(", grey },
                new object[] { "LogisticsWindowUI.Detail.cs", "void DrawMultiStopEndpointRescan(", grey },
                new object[] { "LogisticsWindowUI.Detail.cs", "void DrawDetailSlotButton(", refuse },
                new object[] { "LogisticsWindowUI.Detail.cs", "void DrawRouteRenameButton(", refuse },
                new object[] { "LogisticsWindowUI.Detail.cs", "void CommitRouteRename(", refuse },
                new object[] { "LogisticsWindowUI.Detail.cs", "void DrawCadenceStepper(", refuse },
                new object[] { "LogisticsWindowUI.Detail.cs", "void DrawPriorityStepper(", refuse },
                new object[] { "LogisticsWindowUI.Sections.cs", "void DrawDormantSectionBubble(", grey },
                new object[] { "LogisticsWindowUI.Sections.cs", "void DrawNearMissGroup(", grey },
                new object[] { "LogisticsWindowUI.Sections.cs", "void DrawDismissedSubsection(", grey },
                new object[] { "LogisticsWindowUI.LinkPicker.cs", "void OpenLinkPicker(", refuse },
                new object[] { "LogisticsWindowUI.LinkPicker.cs", "void DrawLinkPickerContents(", refuse },
                new object[] { "LogisticsWindowUI.MainWindowSection.cs", "void DrawMainWindowSection(", grey },
                // Route Trim window
                new object[] { "RouteTrimWindowUI.cs", "void DrawTable(", refuse },
                new object[] { "RouteTrimWindowUI.cs", "bool PressApply(", refuse },
                new object[] { "RouteTrimWindowUI.cs", "void DrawConfirmButton(", grey },
                // Settings: the auto-launch period lives in persistent.sfs (GameParameters)
                new object[] { "SettingsWindowUI.cs", "void DrawSettingsWindow(", grey },
                new object[] { "SettingsWindowUI.cs", "void DrawLoopingSettings(", grey },
                new object[] { "SettingsWindowUI.cs", "void CommitAutoLoopEdit(", refuse },
            };
            return rows;
        }

        // catches: a gated draw, commit or callback losing its lock read in a refactor (the
        // control would draw live again and its edit would be lost at the restore).
        [Theory]
        [MemberData(nameof(GatedMethods))]
        public void SourceGate_EveryGatedMethodReadsTheLock(string file, string signature, string token)
        {
            string body = MethodBody(ReadSource(file), signature);
            Assert.True(body.Contains(token),
                file + " " + signature + " no longer contains " + token
                + " (a per-save edit control drawn or committed outside the rewatch edit lock)");
        }

        // catches: the cancel helpers stopping to drop an editor kind (a rename or period
        // typed before the rewatch would then commit or stay open over a greyed field).
        [Fact]
        public void SourceGate_TheLayoutCancelsDropEveryEditor()
        {
            string missions = MethodBody(ReadSource("MissionsWindowUI.cs"), "void CancelEditsForRewatch(");
            Assert.Contains("renamingMissionId = null", missions);
            Assert.Contains("ClearVesselRowRename()", missions);
            Assert.Contains("CommitMissionLoopPeriodEdit(null)", missions);

            string recordings = MethodBody(ReadSource("RecordingsTableUI.cs"), "void CancelEditsForRewatch(");
            Assert.Contains("renamingRecordingId = null", recordings);
            Assert.Contains("renamingGroup = null", recordings);
            Assert.Contains("loopPeriodFocusedRi = -1", recordings);

            string logistics = MethodBody(ReadSource("LogisticsWindowUI.cs"), "void CancelEditsForRewatch(");
            Assert.Contains("ClearRouteRename()", logistics);
            Assert.Contains("ClearIntervalEdit()", logistics);
            Assert.Contains("linkPickerOpen = false", logistics);

            string settings = MethodBody(ReadSource("SettingsWindowUI.cs"), "void DrawSettingsWindow(");
            int cancel = settings.IndexOf("RewatchEditLock.LogCancelled(", StringComparison.Ordinal);
            Assert.True(cancel >= 0, "Settings must drop an open auto-launch edit when a rewatch starts");
        }

        // catches: the lock helper growing a mutable static (it reads the session's state
        // through RewatchHooks only; a cached copy would need a lifetime and could go stale).
        [Fact]
        public void SourceGate_TheHelperHoldsNoState()
        {
            string src = ReadSource("RewatchEditLock.cs");
            foreach (string line in src.Split('\n'))
            {
                string t = line.Trim();
                if (!t.StartsWith("private static ", StringComparison.Ordinal)
                    && !t.StartsWith("internal static ", StringComparison.Ordinal))
                    continue;
                if (t.Contains(" class "))
                    continue;
                Assert.True(t.Contains("(") || t.Contains("=>") || t.Contains(" const "),
                    "RewatchEditLock declares a static field: " + t);
            }
        }
    }
}
