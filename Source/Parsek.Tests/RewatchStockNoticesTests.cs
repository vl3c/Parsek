using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Parsek.TestCommands;
using Xunit;

namespace Parsek.Tests
{
    [Collection("Sequential")]
    public class RewatchStockNoticesTests
    {
        private const string Sent =
            "Surface Deployed Mystery Goo Observations from The Mun's surface has generated and successfully transmitted 0.000 Science points back to Kerbin";

        // catches: a ground station's "transmitted" message still showing in a rewatch (owner,
        // 2026-12-21), or the hiding reaching play outside the visit.
        [Fact]
        public void SourceMessage_HiddenOnlyInTheVisit()
        {
            Assert.True(RewatchStockNotices.ShouldHideScreen(Sent, true, "DeployedScienceExperiment.SendDataToComms"));
            Assert.False(RewatchStockNotices.ShouldHideScreen(Sent, false, "DeployedScienceExperiment.SendDataToComms"));
        }

        // catches: the filter swallowing messages no listed source posts (a stock refusal, the
        // warp message), or a Parsek message posted by a handler of the stock event.
        [Fact]
        public void OtherMessages_AndParsekOnes_NeverHidden()
        {
            Assert.False(RewatchStockNotices.ShouldHideScreen("Cannot warp faster than 100x while in atmosphere.", true, null));
            Assert.False(RewatchStockNotices.ShouldHideScreen("[Parsek] Next: Bob in 5", true, "ResearchAndDevelopment.SubmitScienceData"));
        }

        [Fact]
        public void Mail_HiddenOnlyInTheVisit()
        {
            Assert.True(RewatchStockNotices.ShouldHideMail(true));
            Assert.False(RewatchStockNotices.ShouldHideMail(false));
        }

        // catches: the inner submission of a station's send closing or renaming the scope, so the
        // station's own message (posted after the submission returns) shows.
        [Fact]
        public void NestedSources_KeepTheOuterNameUntilItEnds()
        {
            Assert.Null(RewatchStockNotices.OpenSource);
            RewatchStockNotices.EnterSource("outer");
            RewatchStockNotices.EnterSource("inner");
            Assert.Equal("outer", RewatchStockNotices.OpenSource);
            RewatchStockNotices.ExitSource();
            Assert.Equal("outer", RewatchStockNotices.OpenSource);
            RewatchStockNotices.ExitSource();
            Assert.Null(RewatchStockNotices.OpenSource);
            RewatchStockNotices.ExitSource();
            Assert.Null(RewatchStockNotices.OpenSource);
        }

        // catches: a renamed or mistyped stock method (its messages would show), and the coroutine
        // resolving to its starter, which returns before anything is posted.
        [Fact]
        public void EverySource_ResolvesToAStockMethod()
        {
            var missing = new List<string>();
            List<MethodBase> targets = RewatchStockNoticeSourcePatch.ResolveTargets(missing);
            Assert.Empty(missing);
            Assert.Equal(RewatchStockNoticeSourcePatch.Sources().Length, targets.Distinct().Count());
            Assert.Equal(RewatchStockNoticeSourcePatch.Sources().Select(s => s.Name),
                targets.Select(RewatchStockNoticeSourcePatch.SourceName));
            Assert.Contains(targets, t => t.Name == "MoveNext");
            Assert.Equal(6, targets.Single(t => t.Name == "SubmitScienceData").GetParameters().Length);
        }

        [Fact]
        public void LogLines_NameTheSourceOnOneLine()
        {
            Assert.Equal("Stock notice hidden during the rewatch: source=A.B 'x y'",
                RewatchStockNotices.FormatHiddenScreen("A.B", "x\ny"));
            Assert.Equal("Mailbox message hidden during the rewatch: 'T' source=(stock)",
                RewatchStockNotices.FormatHiddenMail("T", null));
        }

        // catches: Parsek starting to post to the stock mailbox, which the visit refuses whole.
        [Fact]
        public void ParsekPostsNothingToTheMailbox()
        {
            string root = Path.Combine(FixtureCorpus.RepoRoot(), "Source", "Parsek");
            foreach (string file in Directory.GetFiles(root, "*.cs", SearchOption.AllDirectories))
            {
                if (file.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar)
                    || Path.GetFileName(file) == "ParsekTestCommandAddon.Rewatch.cs") continue; // the probe
                string src = SourceTextCache.ReadAllText(file);
                Assert.False(src.Contains("new MessageSystem.Message("), file);
                Assert.False(Regex.IsMatch(src, @"PostScreenMessage\([^;]*persist: true"), file);
            }
        }

        [Fact]
        public void Patches_ReadTheVisitGate()
        {
            string dir = Path.Combine(FixtureCorpus.RepoRoot(), "Source", "Parsek", "Patches");
            string screen = SourceTextCache.ReadAllText(Path.Combine(dir, "RewatchModNoticePatch.cs"));
            Assert.Contains("RewatchStockNotices.ShouldHideScreen(__1, RewatchHooks.CallIsInVisitFlight(), source)", screen);
            string rest = SourceTextCache.ReadAllText(Path.Combine(dir, "RewatchStockNoticePatches.cs"));
            Assert.Contains("RewatchStockNotices.ShouldHideMail(RewatchHooks.CallIsInVisitFlight())", rest);
        }

        [Theory]
        [InlineData("science-notice", null, null)]
        [InlineData("science-notice", "123", "arg-unread")]
        public void ProbeGrammar(string check, string target, string expected)
        {
            Assert.Equal(expected, TestCommandRewatch.TryParseArgs("probe", null, check, target,
                out TestCommandRewatch.Args args));
            if (expected == null)
                Assert.Equal(RewatchProbeCheck.ScienceNotice, args.Check);
        }

        [Fact]
        public void ProbePayload_SaysWhatShowed()
        {
            var payload = new List<KeyValuePair<string, string>>();
            TestCommandRewatch.AddScienceNoticePayload(payload, true, screenShown: false, mailShown: true);
            Assert.Contains("rewatch=true screenHidden=true mailHidden=false", TestCommandRewatch.FormatPayload(payload));
        }
    }
}
