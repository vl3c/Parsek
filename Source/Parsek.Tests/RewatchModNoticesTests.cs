using System.Collections.Generic;
using System.IO;
using Parsek.TestCommands;
using Xunit;

namespace Parsek.Tests
{
    public class RewatchModNoticesTests
    {
        // catches: BetterTimeWarp's "Disabling EC Usage" / "Enabling EC Usage" still shown while a
        // rewatch warps up and down (owner ruling 2026-12-12).
        [Fact]
        public void BetterTimeWarpEcNotices_HiddenOnlyWhileARewatchRuns()
        {
            Assert.True(RewatchModNotices.ShouldHide("Disabling EC Usage", rewatchRunning: true));
            Assert.True(RewatchModNotices.ShouldHide("Enabling EC Usage", rewatchRunning: true));
            Assert.True(RewatchModNotices.ShouldHide(" Enabling EC Usage ", rewatchRunning: true));
            Assert.False(RewatchModNotices.ShouldHide("Disabling EC Usage", rewatchRunning: false));
            Assert.False(RewatchModNotices.ShouldHide("Enabling EC Usage", rewatchRunning: false));
        }

        // catches: the filter widening past the two exact texts and swallowing stock or Parsek
        // messages in a rewatch (the warp cap message, the end countdown, a stock refusal).
        [Fact]
        public void OtherMessages_NeverHidden()
        {
            foreach (string text in new[]
            {
                null, "", "SAS Disengaged.", "Cannot warp faster than 100x while in atmosphere.",
                "disabling ec usage", "Disabling EC Usage now", "TimeWarp Complete",
            })
                Assert.False(RewatchModNotices.ShouldHide(text, rewatchRunning: true));
        }

        // catches: the Prefix patching an overload that some PostScreenMessage path skips, or
        // reading the gate on another predicate than the rewatch's own.
        [Fact]
        public void Patch_TargetsTheSixArgumentPostMessage_AndReadsTheRewatchGate()
        {
            string src = SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(Path.Combine(
                FixtureCorpus.RepoRoot(), "Source", "Parsek", "Patches", "RewatchModNoticePatch.cs")));
            Assert.Contains("typeof(ScreenMessages), \"PostMessage\"", src);
            Assert.Contains("typeof(ScreenMessageStyle), typeof(Color)", src);
            Assert.Contains("RewatchModNotices.ShouldHide(__1, RewatchHooks.CallIsRunning())", src);
            Assert.Contains("ParsekGameModeGate.CheckInert(", src);
        }
    
        // catches: the live proof's probe parsing wrong or reporting a shown message as hidden.
        [Theory]
        [InlineData("mod-notice", null, null)]
        [InlineData("mod-notice", "123", "arg-unread")]
        [InlineData("modnotice", null, "check-invalid")]
        public void ProbeGrammar_ModNotice(string check, string target, string expected)
        {
            Assert.Equal(expected, TestCommandRewatch.TryParseArgs("probe", null, check, target,
                out TestCommandRewatch.Args args));
            if (expected == null)
            {
                Assert.Equal(RewatchProbeCheck.ModNotice, args.Check);
                Assert.False(TestCommandRewatch.CheckNeedsTarget(args.Check));
            }
        }

        [Theory]
        [InlineData(true, false, "true", "true")]
        [InlineData(false, true, "false", "false")]
        public void ProbePayload_SaysWhetherTheNoticeWasHidden(bool rewatch, bool shown, string rewatchToken,
            string hiddenToken)
        {
            var payload = new List<KeyValuePair<string, string>>();
            TestCommandRewatch.AddModNoticePayload(payload, RewatchModNotices.BetterTimeWarpDisablingEc, rewatch, shown);
            string line = TestCommandRewatch.FormatPayload(payload);
            Assert.Contains("text=Disabling_EC_Usage", line);
            Assert.Contains("rewatch=" + rewatchToken, line);
            Assert.EndsWith("hidden=" + hiddenToken, line);
        }
    }
}
