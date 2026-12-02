using System;
using System.Collections.Generic;
using System.IO;
using Parsek.TestCommands;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The Mission Rewatch confirmation (owner ruling 2026-12-01 16:48Z,
    /// docs/dev/design-mission-rewatch.md 11.15): the Space Center Rewatch button opens a
    /// confirm dialog, only its Rewatch button starts the rewatch, the entry gate is read
    /// again at that press, and the seam's <c>Rewatch op=start</c> bypasses the dialog.
    /// </summary>
    [Collection("Sequential")]
    public class MissionRewatchConfirmDialogTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();
        private readonly Func<string, RewatchEntryVerdict> savedEvaluateEntry;
        private readonly Action<string> savedRequestStart;
        private readonly List<string> started = new List<string>();

        public MissionRewatchConfirmDialogTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            savedEvaluateEntry = RewatchHooks.EvaluateEntry;
            savedRequestStart = RewatchHooks.RequestStart;
            RewatchHooks.RequestStart = treeId => started.Add(treeId);
        }

        public void Dispose()
        {
            RewatchHooks.EvaluateEntry = savedEvaluateEntry;
            RewatchHooks.RequestStart = savedRequestStart;
            ParsekLog.ResetTestOverrides();
        }

        // ------------------------------------------------------------------ pure parts

        [Fact]
        public void Message_NamesTheMissionAndSaysWhatHappens()
        {
            string msg = MissionsWindowUI.BuildMissionRewatchConfirmMessage("Mun Express");
            Assert.StartsWith("Rewatch \"Mun Express\" from its launch?", msg);
            Assert.Equal("Rewatch \"Mun Express\" from its launch?\n\n"
                + "The game saves now, loads the launch and plays the mission back as a ghost. "
                + "Leaving brings you back to current time with your save as it is now.", msg);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        public void Message_WithNoName_ReadsThisMission(string name)
        {
            string msg = MissionsWindowUI.BuildMissionRewatchConfirmMessage(name);
            Assert.StartsWith("Rewatch this mission from its launch?", msg);
            Assert.DoesNotContain("\"\"", msg);
        }

        [Fact]
        public void Dialog_CarriesTheParsekPrefixAndTheHouseShape()
        {
            Assert.True(TestCommandUiDialog.IsParsekDialogName(MissionsWindowUI.RewatchConfirmDialogName));
            Assert.Equal("Confirm: Rewatch Mission", MissionsWindowUI.RewatchConfirmTitle);
            Assert.Equal("Rewatch", MissionsWindowUI.RewatchConfirmButton);
            Assert.Equal("Cancel", MissionsWindowUI.RewatchConfirmCancelButton);
        }

        [Fact]
        public void GateRecheck_AllowedStarts()
        {
            Assert.True(MissionsWindowUI.ShouldStartRewatchOnConfirm(new RewatchEntryVerdict(), out string refusal));
            Assert.Null(refusal);
        }

        [Fact]
        public void GateRecheck_RefusedGivesTheTokenAndTheButtonsHover()
        {
            var verdict = RewatchEntryVerdict.Refuse("refly-active", "Not available during a Re-Fly");
            Assert.False(MissionsWindowUI.ShouldStartRewatchOnConfirm(verdict, out string refusal));
            Assert.Contains("reason=refly-active", refusal);
            Assert.Contains("Not available during a Re-Fly", refusal);
        }

        // ------------------------------------------------------------------ the confirm press

        [Fact]
        public void Confirm_GateStillOpen_QueuesTheStartAndLogs()
        {
            RewatchHooks.EvaluateEntry = treeId => new RewatchEntryVerdict();
            var mission = new Mission { Name = "Mun Express", TreeId = "tree-1" };

            MissionsWindowUI.ConfirmMissionRewatch(mission);

            Assert.Equal(new[] { "tree-1" }, started.ToArray());
            Assert.Contains(logLines, l => l.Contains("[Rewatch]")
                && l.Contains("Confirm dialog confirmed mission='Mun Express' tree=tree-1"));
        }

        [Fact]
        public void Confirm_GateClosedWhileTheDialogStood_StartsNothingAndLogs()
        {
            RewatchHooks.EvaluateEntry = treeId =>
                RewatchEntryVerdict.Refuse("pending-tree", "A flight waits for Merge or Discard");
            var mission = new Mission { Name = "Mun Express", TreeId = "tree-1" };

            MissionsWindowUI.ConfirmMissionRewatch(mission);

            Assert.Empty(started);
            Assert.Contains(logLines, l => l.Contains("[Rewatch]")
                && l.Contains("entry gate now refuses")
                && l.Contains("reason=pending-tree"));
            Assert.DoesNotContain(logLines, l => l.Contains("Rewatch pressed"));
        }

        // ------------------------------------------------------------------ wiring (source)

        [Fact]
        public void Wiring_TheRowButtonOpensTheDialogAndNeverPressesDirectly()
        {
            string body = MethodBody(ReadSource("UI", "MissionsWindowUI.Interact.cs"), "void DrawMissionRewatchButton(");
            Assert.Contains("ShowMissionRewatchConfirmation(mission)", body);
            Assert.DoesNotContain("PressMissionRewatch(", body);
            Assert.DoesNotContain("CallRequestStart(", body);
        }

        [Fact]
        public void Wiring_OnlyTheConfirmButtonPresses_AfterReadingTheGateAgain()
        {
            string src = ReadSource("UI", "MissionsWindowUI.Interact.cs");
            string show = MethodBody(src, "void ShowMissionRewatchConfirmation(");
            Assert.Contains("PopupDialog.SpawnPopupDialog(", show);
            Assert.Contains("RewatchConfirmDialogName", show);
            Assert.Contains("ConfirmMissionRewatch(capturedMission)", show);
            Assert.DoesNotContain("PressMissionRewatch(", show);

            string confirm = MethodBody(src, "void ConfirmMissionRewatch(");
            int gate = confirm.IndexOf("RewatchHooks.CallEvaluateEntry(", StringComparison.Ordinal);
            int press = confirm.IndexOf("PressMissionRewatch(mission)", StringComparison.Ordinal);
            Assert.True(gate >= 0 && press > gate, "the confirm press must read the entry gate before it presses");
        }

        [Fact]
        public void Wiring_TheSeamStartBypassesTheDialog()
        {
            // Lane MRW-1 drives `Rewatch op=start`: it must reach the press with no dialog in
            // between (a standing modal would hang the lane until its budget).
            string seam = ReadSource("TestCommands", "ParsekTestCommandAddon.Rewatch.cs");
            Assert.Contains("MissionsWindowUI.PressMissionRewatch(mission)", seam);
            Assert.DoesNotContain("ShowMissionRewatchConfirmation", seam);
            Assert.DoesNotContain("ConfirmMissionRewatch", seam);
            Assert.DoesNotContain("RewatchConfirmDialogName", seam);

            string press = MethodBody(ReadSource("UI", "MissionsWindowUI.Interact.cs"), "void PressMissionRewatch(");
            Assert.Contains("RewatchHooks.CallRequestStart(", press);
            Assert.DoesNotContain("ShowMissionRewatchConfirmation", press);
            Assert.DoesNotContain("SpawnPopupDialog", press);
        }

        private static string ReadSource(params string[] parts)
        {
            var all = new List<string> { AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "..", "Source", "Parsek" };
            all.AddRange(parts);
            return SourceScanText.StripCommentsAndMaskLiterals(File.ReadAllText(Path.GetFullPath(Path.Combine(all.ToArray()))));
        }

        // The body of the one method whose signature contains `signature`, braces matched (the
        // text has its comments stripped and its literals masked, so a brace in either is gone).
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
    }
}
