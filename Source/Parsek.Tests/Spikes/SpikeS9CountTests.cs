using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using HarmonyLib;
using KSP.UI.Screens.DebugToolbar;
using KSP.UI.Screens.DebugToolbar.Screens;
using KSP.UI.Screens.DebugToolbar.Screens.Cheats;
using Parsek.InGameTests.Spikes;
using UnityEngine;
using Xunit;

namespace Parsek.Tests.Spikes
{
    // Spike branch only (mp/spike-s9). The press table against the reference assembly and the hook
    // table, and the counting that turns lines into answers.
    public class SpikeS9TableTests
    {
        private static readonly IReadOnlyList<SpikeS9Tool> Tools = SpikeS9Table.All();

        [Fact]
        public void EveryControlAndHandler_ExistsOnItsStockPage()
        {
            var bad = new List<string>();
            foreach (SpikeS9Tool t in Tools)
            {
                if (t.Control != null)
                {
                    string type = AccessTools.Field(t.Page, t.Control)?.FieldType.Name ?? "missing";
                    if (!new[] { "Button", "Toggle", "Slider", nameof(DebugScreenToggle) }.Contains(type))
                        bad.Add(t.Id + ": field " + t.Control + " is " + type);
                }
                if (t.Handler != null && AccessTools.Method(t.Page, t.Handler) == null) bad.Add(t.Id + ": no method " + t.Handler);
                if (t.Control == null && t.Page != typeof(MaxProgression)) bad.Add(t.Id + ": nothing to press");
            }
            Assert.Empty(bad);
        }

        [Fact]
        public void OnlyTheDifficultySwitches_HaveNoNamedHandler()
        {
            Assert.All(Tools, t => Assert.Equal(t.Group == SpikeS9Table.Difficulty, t.Handler == null));
        }

        [Fact]
        public void EveryWantedEntryPoint_IsAHook_AndEveryHookIsPressedOrNamedAsNotPressed()
        {
            var hooks = new HashSet<string>(SpikeS9Hooks.All().Select(h => h.Tool));
            var wanted = new HashSet<string>(Tools.SelectMany(t => t.Wants)
                .Where(w => w.Kind == SpikeS9Format.KindObserved).Select(w => w.Name));
            Assert.Empty(wanted.Except(hooks));
            // physics-save writes the copy's physics file; targetv only aims; the legacy window is
            // pressed only when a scene has it.
            Assert.Equal(new[] { "console-targetv", "legacy-experience", "legacy-funds", "legacy-reputation", "legacy-science", "physics-save" },
                hooks.Except(wanted).OrderBy(s => s, StringComparer.Ordinal).ToArray());
        }

        [Fact]
        public void EveryCheatOption_IsPressedAndPolled()
        {
            var polled = new HashSet<string>(Tools.SelectMany(t => t.Wants).Where(w => w.Kind == SpikeS9Format.KindPoll).Select(w => w.Name));
            var options = typeof(CheatOptions).GetFields(BindingFlags.Public | BindingFlags.Static)
                .Where(f => f.FieldType == typeof(bool)).Select(f => "CheatOptions." + f.Name).ToList();
            Assert.Equal(13, options.Count);
            Assert.Empty(options.Except(polled));
        }

        [Fact]
        public void Ids_AreUnique_CountsAreThreePressesOrSixClicks()
        {
            Assert.Equal(Tools.Count, Tools.Select(t => t.Id).Distinct().Count());
            Assert.All(Tools.Where(t => t.Id != "contract-generate"), t => Assert.True(t.Presses == 3 || t.Presses == 6, t.Id));
            Assert.Equal(22, Tools.Count(t => t.IsSwitch));
            Assert.All(Tools, t => Assert.Contains(t.Wants, w => w.PerPress == 1));
        }

        [Fact]
        public void PrivateStockNames_TheDriverReads_Exist()
        {
            Assert.Equal(typeof(DebugScreen), AccessTools.Field(typeof(DebugScreenSpawner), "screen").FieldType);
            Assert.Equal(typeof(AddDebugScreens), AccessTools.Field(typeof(DebugScreenSpawner), "debugScreens").FieldType);
            Assert.NotNull(AccessTools.Method(typeof(DebugScreen), "SelectItem", new[] { typeof(string), typeof(string), typeof(RectTransform) }));
            Assert.Equal(typeof(Vessel), AccessTools.Property(typeof(SetOrbit), "SelectedVessel").PropertyType);
            Assert.Equal(typeof(List<KSPAchievements.PointOfInterest>), AccessTools.Field(typeof(ProgressTracking), "NonCheatablePOIs").FieldType);
            Assert.Equal(typeof(double), AccessTools.Field(typeof(ProgressNode), "AchieveDate").FieldType);
            Assert.Equal("text", AccessTools.Field(typeof(DebugScreenConsole), "inputField").FieldType.GetProperty("text").Name);
        }

        [Theory]
        [InlineData(0, 0, 0, 0, 0)]
        [InlineData(1, 0, 0, 0, 1)]
        [InlineData(4, 3, 2, 1, 1)]   // a new career whose nine generated offers all failed
        [InlineData(7, 4, 3, 1, 3)]
        [InlineData(9, 6, 3, 3, 3)]
        [InlineData(13, 6, 3, 3, 3)]
        public void PlanContracts_SpendsTheOffers(int offered, int accept, int complete, int cancel, int decline)
        {
            SpikeS9Table.PlanContracts(offered, out int a, out int c, out int x, out int d);
            Assert.Equal(new[] { accept, complete, cancel, decline }, new[] { a, c, x, d });
            Assert.True(a + d <= offered && c + x <= a);
        }
    }

    /// <summary>The lanes' log contracts against lines made by the code that writes them.</summary>
    public class SpikeS9LaneLogTests
    {
        private static string ScenarioDir => Path.Combine(SpikeS9TallyTests.RepoRoot(), "harness", "scenarios");

        public static IEnumerable<object[]> Lanes()
            => Directory.GetFiles(ScenarioDir, "SPIKE-S9-*.toml").Select(f => new object[] { Path.GetFileNameWithoutExtension(f) });

        private static List<string> Patterns(string toml, string key)
        {
            string body = Regex.Match(toml, "^" + key + " = \\[\r?\n(.*?)^\\]", RegexOptions.Multiline | RegexOptions.Singleline).Groups[1].Value;
            return Regex.Matches(body, "^  \"(.*)\",\r?$", RegexOptions.Multiline).Cast<Match>()
                .Select(m => m.Groups[1].Value.Replace("\\\\", "\\")).ToList();
        }

        /// <summary>Every CHECK name the S9 code can write.</summary>
        private static HashSet<string> CheckNames()
        {
            var names = new HashSet<string>(SpikeS9Table.All().Select(t => "s9.press." + t.Id));
            string source = File.ReadAllText(Path.Combine(SpikeS9TallyTests.RepoRoot(), "Source", "Parsek", "InGameTests", "Spikes", "S9", "SpikeS9Tests.cs"));
            foreach (Match m in Regex.Matches(source, "\"(s9\\.[a-z.\\-]+)\"")) names.Add(m.Groups[1].Value);
            return names;
        }

        [Fact]
        public void SevenLanes() => Assert.Equal(7, Lanes().Count());

        [Theory]
        [MemberData(nameof(Lanes))]
        public void EveryRequiredPattern_MatchesALineTheCodeWrites_AndNoForbiddenOneDoes(string lane)
        {
            string toml = File.ReadAllText(Path.Combine(ScenarioDir, lane + ".toml"));
            var log = new List<string>
            {
                "[Parsek][INFO][Spike] " + SpikeArming.FormatArmedMessage(SpikeArming.ParseList("S9")),
                "[Parsek][INFO][Spike] patch summary: applied=1 failed=0 noPatches=0 root=x",
                "[Parsek][INFO][Spike.S9] " + SpikeS9Format.FormatHooks(SpikeS9Hooks.All().Count, 0, 0),
            };
            foreach (Match m in Regex.Matches(toml, "category = \"(SpikeS9\\w+)\""))
                log.Add(Parsek.InGameTests.InGameTestRunner.FormatBatchCompleteLine(1, 1, 0, 0, m.Groups[1].Value, "FLIGHT"));
            log.AddRange(CheckNames().Select(n => "[Parsek][INFO][Spike.S9] "
                + SpikeCheck.FormatLine(n, SpikeVerdict.Pass, "l", "m", "", null)));
            List<string> required = Patterns(toml, "required"), forbidden = Patterns(toml, "forbidden");
            Assert.True(required.Count >= 6 && forbidden.Count == 3);
            Assert.All(required, p => Assert.Contains(log, l => Regex.IsMatch(l, p)));
            Assert.All(forbidden, p => Assert.DoesNotContain(log, l => Regex.IsMatch(l, p)));
            // An answer that could not be measured must not satisfy the lane.
            foreach (string p in required.Where(p => p.StartsWith("CHECK", StringComparison.Ordinal)))
                Assert.DoesNotMatch(p, Regex.Match(p, "CHECK [^ ]+").Value.Replace("\\", "") + " NOT-MEASURED label=l");
            // A missing hook reds it.
            Assert.DoesNotContain(required.Where(p => p.Contains("hooks")), p => Regex.IsMatch("[Spike.S9] " + SpikeS9Format.FormatHooks(84, 1, 0), p));
        }

        [Fact]
        public void EveryS9Category_IsRunByExactlyOneLane()
        {
            var inCode = typeof(SpikeS9InGameTests).GetMethods()
                .Select(m => (Parsek.InGameTests.InGameTestAttribute)Attribute.GetCustomAttribute(m, typeof(Parsek.InGameTests.InGameTestAttribute)))
                .Where(a => a != null).Select(a => a.Category).OrderBy(c => c, StringComparer.Ordinal).ToArray();
            var inLanes = Lanes().SelectMany(l => Regex.Matches(File.ReadAllText(Path.Combine(ScenarioDir, l[0] + ".toml")),
                "args = \\{ category = \"(\\w+)\"").Cast<Match>().Select(m => m.Groups[1].Value)).OrderBy(c => c, StringComparer.Ordinal).ToArray();
            Assert.Equal(inCode, inLanes);
        }
    }

    public class SpikeS9TallyTests
    {
        private static SpikeS9Line L(string kind, string name, string scope = "none", string detail = "")
            => kind == SpikeS9Format.KindEvent
                ? new SpikeS9Line { Kind = kind, Tool = "-", Entry = name, Scope = scope, Detail = detail }
                : new SpikeS9Line { Kind = kind, Tool = name, Entry = "Type.Method", Scope = scope, Detail = detail };

        private static SpikeS9Line Seen(string tool) => L(SpikeS9Format.KindObserved, tool);

        private static SpikeS9Press P(params SpikeS9Line[] lines)
        {
            var p = new SpikeS9Press { Route = SpikeS9Press.Click };
            p.Lines.AddRange(lines);
            return p;
        }

        private static readonly SpikeS9Tool MaxTech = SpikeS9Table.Tool("max-tech");

        [Fact]
        public void OneLinePerPress_Passes_AsEntryPoint()
        {
            var one = new[] { Seen("max-tech"), Seen("CheatTechnology"), L(SpikeS9Format.KindEvent, "OnTechnologyResearched", "max-tech") };
            SpikeS9Result r = SpikeS9Tally.Judge(MaxTech, new[] { P(one), P(one.Take(2).ToArray()), P(one.Take(2).ToArray()) });
            Assert.Equal(SpikeVerdict.Pass, r.Verdict);
            Assert.Equal(SpikeS9Tally.ClassEntry, r.Class);
            Assert.Equal("presses=3 route=click max-tech=1,1,1 CheatTechnology=1,1,1 OnTechnologyResearched=1,0,0", r.Measured);
            Assert.Equal("per press: max-tech=1 CheatTechnology=1", r.Limit);
            Assert.Equal("mouse reaches it", r.Note);
        }

        [Fact]
        public void ADoubleLine_AMissingLine_AndAStray_EachFail()
        {
            SpikeS9Press good = P(Seen("max-tech"), Seen("CheatTechnology"));
            Assert.Equal(SpikeVerdict.Fail, SpikeS9Tally.Judge(MaxTech, new[] { good, P(Seen("max-tech"), Seen("max-tech"), Seen("CheatTechnology")), good }).Verdict);
            // Three lines for three presses in total, but not one each.
            SpikeS9Result shifted = SpikeS9Tally.Judge(MaxTech, new[] { P(Seen("max-tech"), Seen("max-tech"), Seen("CheatTechnology")), P(Seen("CheatTechnology")), good });
            Assert.Equal(SpikeVerdict.Fail, shifted.Verdict);
            Assert.Equal("entry point, wrong count", shifted.Class);
            SpikeS9Result stray = SpikeS9Tally.Judge(MaxTech, new[] { good, good, P(Seen("max-tech"), Seen("CheatTechnology"), Seen("post-orbit-set")) });
            Assert.Equal(SpikeVerdict.Fail, stray.Verdict);
            Assert.Contains("strays=post-orbit-set", stray.Measured);
        }

        [Fact]
        public void NothingSeen_IsNotObserved_ButAnUndeliveredPressIsNotMeasured()
        {
            SpikeS9Result none = SpikeS9Tally.Judge(MaxTech, new[] { P(), P(), P() });
            Assert.Equal((SpikeVerdict.Fail, SpikeS9Tally.ClassNone), (none.Verdict, none.Class));
            SpikeS9Press good = P(Seen("max-tech"), Seen("CheatTechnology"));
            SpikeS9Result undelivered = SpikeS9Tally.Judge(MaxTech, new[] { good, good, new SpikeS9Press { Note = "greyed out" } });
            Assert.Equal((SpikeVerdict.NotMeasured, SpikeS9Tally.ClassNotMeasured), (undelivered.Verdict, undelivered.Class));
            Assert.Contains("greyed out", undelivered.Note);
            Assert.Equal(SpikeVerdict.NotMeasured, SpikeS9Tally.Judge(MaxTech, new SpikeS9Press[0]).Verdict);
        }

        [Fact]
        public void ADifficultySwitch_IsPollingOnly_WithItsDelay()
        {
            SpikeS9Tool t = SpikeS9Table.Tool("difficulty-allowQuickSaving");
            var presses = Enumerable.Range(0, 6).Select(i =>
            {
                SpikeS9Press p = P(L(SpikeS9Format.KindPoll, "Flight.CanQuickSave"));
                p.PollDelay = 0.25 * i;
                return p;
            }).ToList();
            SpikeS9Result r = SpikeS9Tally.Judge(t, presses);
            Assert.Equal((SpikeVerdict.Pass, SpikeS9Tally.ClassPoll), (r.Verdict, r.Class));
            Assert.StartsWith("poll delay mean 0.63 s max 1.25 s", r.Note);
            presses[3].Lines.Clear();
            r = SpikeS9Tally.Judge(t, presses);
            Assert.Equal((SpikeVerdict.Fail, SpikeS9Tally.ClassNone), (r.Verdict, r.Class));
        }

        [Fact]
        public void AZeroWant_FailsWhenTheLineAppears()
        {
            SpikeS9Tool t = SpikeS9Table.Tool("set-orbit");
            SpikeS9Line taken = new SpikeS9Line { Kind = SpikeS9Format.KindParsek, Tool = "-", Entry = SpikeS9Table.TeleportTaken };
            SpikeS9Press good = P(Seen("set-orbit"), taken);
            Assert.Equal(SpikeVerdict.Pass, SpikeS9Tally.Judge(t, new[] { good, good, good }).Verdict);
            Assert.Equal(SpikeVerdict.Fail, SpikeS9Tally.Judge(t, new[] { good, good, P(Seen("set-orbit"), taken, Seen("post-orbit-set")) }).Verdict);
            Assert.Equal(SpikeVerdict.Fail, SpikeS9Tally.Judge(t, new[] { good, good, P(Seen("set-orbit")) }).Verdict);
        }

        [Fact]
        public void With_ReplacesOneCount_AndLeavesTheTableAlone()
        {
            SpikeS9Tool left = SpikeS9Table.Tool("max-progress-left");
            SpikeS9Tool live = left.With(SpikeS9Format.KindObserved, "CheatComplete", 251);
            Assert.Equal(251, live.Wants.Single(w => w.Name == "CheatComplete").PerPress);
            Assert.Equal(SpikeS9Want.Any, left.Wants.Single(w => w.Name == "CheatComplete").PerPress);
            Assert.Equal((4, 6), (left.Times(4).Presses, SpikeS9Table.Tool("no-crash-damage").Presses));
        }

        private static List<SpikeS9Line> OrdinarySession() => SpikeS9Tally.ControlSteps
            .Select(s => L(SpikeS9Format.KindEvent, s[1], "none", "value=1 " + s[2])).ToList();

        [Fact]
        public void Control_OrdinaryPlay_HasNoHits_AndNamesEachMissingStep()
        {
            List<SpikeS9Line> lines = OrdinarySession();
            Assert.Empty(SpikeS9Tally.FalsePositives(lines));
            string[] every = SpikeS9Tally.ControlA.Union(SpikeS9Tally.ControlB).ToArray();
            Assert.Equal(SpikeS9Tally.ControlSteps.Select(s => s[0]).OrderBy(s => s), every.OrderBy(s => s));
            Assert.Empty(SpikeS9Tally.MissingControlSteps(lines, every));
            lines.RemoveAll(l => l.Detail.Contains("ScienceTransmission"));
            Assert.Equal(new[] { "transmit" }, SpikeS9Tally.MissingControlSteps(lines, SpikeS9Tally.ControlB).ToArray());
            Assert.Empty(SpikeS9Tally.MissingControlSteps(lines, SpikeS9Tally.ControlA));
        }

        [Fact]
        public void Control_EachKindOfDebugLine_IsAHit()
        {
            List<SpikeS9Line> lines = OrdinarySession();
            lines.Add(Seen("post-orbit-set"));
            lines.Add(L(SpikeS9Format.KindPoll, "CheatOptions.NoCrashDamage"));
            lines.Add(L(SpikeS9Format.KindEvent, "OnProgressComplete", "max-progress", "node=Orbit"));
            lines.Add(L(SpikeS9Format.KindEvent, "OnFundsChanged", "none", "value=1 reason=Cheating"));
            lines.Add(new SpikeS9Line { Kind = SpikeS9Format.KindBaseline, Tool = "-", Entry = "baseline" });
            Assert.Equal(new[] { "observed:post-orbit-set", "poll:CheatOptions.NoCrashDamage", "scoped:OnProgressComplete", "cheating:OnFundsChanged" },
                SpikeS9Tally.FalsePositives(lines).ToArray());
        }

        [Fact]
        public void ProgressEventsAndFields()
        {
            Assert.Equal("Reached+Complete", SpikeS9Tally.ProgressEvents(new[]
                { L(SpikeS9Format.KindEvent, "OnProgressComplete"), L(SpikeS9Format.KindEvent, "OnProgressReached") }));
            Assert.Equal("none", SpikeS9Tally.ProgressEvents(new SpikeS9Line[0]));
            Assert.Equal("Mun/Landing", SpikeS9Tally.Field("node=Mun/Landing alreadyComplete=false", "node"));
            Assert.Null(SpikeS9Tally.Field(null, "node"));
        }

        // ---- why the observer's prefixes run first ----

        private static class Refused
        {
            internal static int Seen;
            [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
            internal static void Handler(bool state) { Seen += 1000; }
            internal static bool Refuse() => false;
            internal static void Observe(MethodBase __originalMethod, object[] __args, out bool __state) { __state = true; Seen++; }
        }

        [Theory]
        [InlineData(Priority.First, 1)]
        [InlineData(Priority.Normal, 0)]
        public void APrefixAfterARefusal_SeesNothing_SoTheObserverGoesFirst(int priority, int expected)
        {
            var harmony = new Harmony("com.parsek.spike.test." + priority);
            MethodInfo target = AccessTools.Method(typeof(Refused), nameof(Refused.Handler));
            try
            {
                harmony.Patch(target, prefix: new HarmonyMethod(typeof(Refused), nameof(Refused.Refuse)));
                harmony.Patch(target, prefix: new HarmonyMethod(typeof(Refused), nameof(Refused.Observe)) { priority = priority });
                Refused.Seen = 0;
                Refused.Handler(true);
                Assert.Equal(expected, Refused.Seen);
            }
            finally { harmony.UnpatchAll(harmony.Id); }
        }

        [Fact]
        public void EveryObserverPrefix_IsAppliedFirst()
        {
            string source = System.IO.File.ReadAllText(System.IO.Path.Combine(RepoRoot(),
                "Source", "Parsek", "InGameTests", "Spikes", "S9", "SpikeS9Cheats.cs"));
            Assert.Contains("new HarmonyMethod(Own(prefix)) { priority = Priority.First }", source);
        }

        internal static string RepoRoot()
        {
            string dir = AppDomain.CurrentDomain.BaseDirectory;
            while (dir != null && !System.IO.Directory.Exists(System.IO.Path.Combine(dir, "Source", "Parsek.Tests"))) dir = System.IO.Path.GetDirectoryName(dir);
            return dir;
        }
    }
}
