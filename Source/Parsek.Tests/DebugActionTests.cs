using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Contracts;
using Parsek.Patches;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>The cheat switches and the debug menu's buttons that mark a race flight or its save (plan R3E-09).</summary>
    [Collection("Sequential")]
    public class DebugActionTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();
        private readonly FlightRecorder recorder = new FlightRecorder();
        private readonly Recording rec = new Recording { RecordingId = "live", TreeId = "t", VesselName = "Ship" };
        private readonly bool[] settings = new bool[CheatOptionsWatch.Settings.Length];
        private readonly HashSet<string> on = new HashSet<string>();
        private object game = new object();

        public DebugActionTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekGameModeGate.ResetForTesting();
            Reset();
            var tree = new RecordingTree { Id = "t", TreeName = "T", RootRecordingId = "live", ActiveRecordingId = "live" };
            tree.AddOrReplaceRecording(rec);
            recorder.ActiveTree = tree;
            recorder.IsRecording = true;
            PhysicsFramePatch.ActiveRecorder = recorder;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            CheatOptionsWatch.ReadForTesting = () =>
            {
                var look = new CheatOptionsLook { Game = game, Values = (bool[])settings.Clone() };
                look.On.UnionWith(on);
                return look;
            };
            FactCapture.ArmForLoadedSave(true, "race");
        }

        private static void Reset()
        {
            FactCapture.ArmForLoadedSave(false, "test");
            FactCapture.ResetForTesting();
            DebugActions.ResetForTesting();
            CheatOptionsWatch.ResetForTesting();
            CheatSwitchMemory.ResetForTesting();
        }

        public void Dispose()
        {
            PhysicsFramePatch.ActiveRecorder = null;
            Reset();
            ParsekLog.ResetTestOverrides();
        }

        private string Tools() => string.Join(" ", (rec.ToolUses ?? new List<ToolUse>()).Select(u => u.Kind + ":" + u.Detail + "@" + u.FirstUT));

        private static string Marks() => string.Join(" ", FactCapture.SaveMarks().Select(m => m.Kind + ":" + m.Detail + "@" + m.UT));

        private static List<string> Names(List<KeyValuePair<ToolKind, string>> used) => used.ConvertAll(u => u.Key + ":" + u.Value);

        // ------------------------------------------------------------------ the switches

        [Fact]
        public void Diff_NamesWhatWentOn_AndNothingThatWentOff()
        {
            Assert.Equal(new[] { "InfinitePropellant", "NoCrashDamage" },
                CheatOptionsWatch.Diff(null, new[] { "NoCrashDamage", "InfinitePropellant", "AllowPartClipping", "BiomesVisible", "PauseOnVesselUnpack" }));
            Assert.Equal(new[] { "UnbreakableJoints" },
                CheatOptionsWatch.Diff(new[] { "NoCrashDamage" }, new[] { "NoCrashDamage", "UnbreakableJoints" }));
            Assert.Empty(CheatOptionsWatch.Diff(new[] { "NoCrashDamage" }, new string[0]));
        }

        /// <summary>KSP's own class has each of them, and what it has beside them marks nothing by ruling.</summary>
        [Fact]
        public void EverySwitchOfKsp_IsWatched_OrNamedAsHarmless()
        {
            var harmless = new[] { "AllowPartClipping", "NonStrictAttachmentOrientation", "BiomesVisible", "PauseOnVesselUnpack" };
            Assert.Equal(typeof(CheatOptions).GetFields(BindingFlags.Public | BindingFlags.Static).Where(f => f.FieldType == typeof(bool))
                .Select(f => f.Name).OrderBy(n => n), CheatOptionsWatch.Switches.Concat(harmless).OrderBy(n => n));
        }

        [Fact]
        public void KspsOwnSwitches_AreRead()
        {
            CheatOptionsWatch.ReadForTesting = null;
            foreach (string name in CheatOptionsWatch.Switches)
            {
                FieldInfo field = typeof(CheatOptions).GetField(name);
                field.SetValue(null, true);
                try
                {
                    Assert.Equal(new[] { "CheatOption:" + name }, Names(new CheatOptionsWatch().Begin()));
                }
                finally
                {
                    field.SetValue(null, false);
                }
            }
        }

        [Fact]
        public void ASwitch_MarksFromTheStartOrFromTheLookThatSeesIt()
        {
            on.Add("InfinitePropellant");
            recorder.NoteToolsOnAtStart(null, 100);
            Assert.Equal("CheatOption:InfinitePropellant@100", Tools());
            var watch = new CheatOptionsWatch();
            watch.Begin();
            on.Clear();
            Assert.Empty(watch.Look());
            on.Add("InfinitePropellant");
            Assert.Equal(new[] { "CheatOption:InfinitePropellant" }, Names(watch.Look()));
            Assert.Empty(watch.Look());
        }

        [Fact]
        public void ALook_ComesOnceASecond()
        {
            var watch = new CheatOptionsWatch();
            Assert.Equal(new[] { true, false, false, true, false }, new[] { 10, 10.5, 10.99, 11, 11.5 }.Select(watch.IsDue));
        }

        [Fact]
        public void OutsideARaceSave_NobodyLooks()
        {
            FactCapture.ArmForLoadedSave(false, "no-mark");
            CheatOptionsWatch.ReadForTesting = () => throw new InvalidOperationException("looked");
            FactCapture.InstallContentLook(() => throw new InvalidOperationException("looked"));
            try
            {
                recorder.NoteToolsOnAtStart(null, 100);
                recorder.TickToolLook(5);
                recorder.NoteSettingsWindow(true);
                FactCapture.LookAtContentAgain();
            }
            finally
            {
                FactCapture.InstallContentLook(null);
            }
            Assert.Equal("", Tools());
        }

        // ------------------------------------------------------------------ the difficulty page

        [Fact]
        public void ASettingThatChangesWhileStocksWindowIsClosed_IsADebugAction()
        {
            var watch = new CheatOptionsWatch();
            Assert.Empty(watch.Begin());
            settings[3] = true;
            Assert.Equal(new[] { "DebugAction:difficulty-CanLeaveToEditor" }, Names(watch.Look()));
            Assert.Empty(watch.Look());

            watch.NoteSettingsWindow(true);
            settings[0] = true;
            Assert.Empty(watch.Look());
            settings[1] = true;
            // Closed, and what it applied is not looked at before now.
            watch.NoteSettingsWindow(false);
            Assert.Empty(watch.Look());
            settings[2] = true;
            Assert.Equal(new[] { "DebugAction:difficulty-CanRestart" }, Names(watch.Look()));

            // Another load has its own settings.
            game = new object();
            settings[4] = true;
            Assert.Empty(watch.Look());
        }

        [Fact]
        public void OpenedAndClosedBetweenTwoLooks_ItStillCounts()
        {
            var watch = new CheatOptionsWatch();
            watch.Begin();
            watch.NoteSettingsWindow(true);
            settings[5] = true;
            watch.NoteSettingsWindow(false);
            Assert.Empty(watch.Look());
        }

        // ------------------------------------------------------------------ the buttons

        private static void Press(string action, double ut, Action inside = null)
        {
            DebugActions.Enter(action);
            inside?.Invoke();
            DebugActions.Exit(action, ut);
        }

        [Fact]
        public void APress_MarksTheFlight_AndWithNoneTheSave()
        {
            Press(DebugActions.MaxTech, 10);
            Press(DebugActions.Repair, 11);
            Assert.Equal("DebugAction:max-tech@10 DebugAction:repair@11", Tools());
            Assert.Equal("", Marks());

            recorder.IsRecording = false;
            Press(DebugActions.MaxTech, 20);
            Press(DebugActions.Repair, 21);
            PhysicsFramePatch.ActiveRecorder = null;
            Press(DebugActions.ConsoleAll, 22);
            Press(DebugActions.MaxFacilities, 23);
            Press(DebugActions.MaxExperience, 24);
            Press("contract-complete", 25);
            Assert.Equal("debug-progression:max-tech@20 debug-progression:console-b4d455@22 debug-progression:max-facilities@23 debug-progression:max-xp@24", Marks());
            Assert.Equal("DebugAction:max-tech@10 DebugAction:repair@11", Tools());
        }

        [Fact]
        public void APressThatDidNothing_OrInAnotherSave_MarksNothing()
        {
            DebugActions.Enter("contract-left");
            DebugActions.Exit(null, 10);
            FactCapture.ArmForLoadedSave(false, "no-mark");
            Press(DebugActions.MaxTech, 11);
            recorder.IsRecording = false;
            Press(DebugActions.MaxTech, 12);
            Assert.Equal("", Tools() + Marks());
        }

        [Fact]
        public void TheMilestonesOfAPress_AreKept_AndLoggedInOneLine()
        {
            recorder.IsRecording = false;
            Press(DebugActions.MaxProgression, 30, () =>
            {
                for (int i = 1; i <= 6; i++)
                    DebugActions.NoteCompletion("m" + i, 30);
                DebugActions.NoteCompletion("m1", 30);
            });
            Assert.Equal(new[] { "m1", "m2", "m3", "m4", "m5", "m6" }, FactCapture.DebugCompletions().Select(d => d.MilestoneId));
            Assert.Equal("debug-progression:max-progression@30", Marks());
            Assert.Contains(logLines, l => l.EndsWith("Milestones completed by a debug button: action=max-progression count=6 ut=30 first=m1,m2,m3,m4"));
            Assert.Equal(2, logLines.Count(l => l.Contains("[INFO][FactCapture]") && !l.Contains("Armed")));
        }

        [Fact]
        public void WhatAPressLeftOn_IsOnAtTheNextStart()
        {
            recorder.IsRecording = false;
            DebugActions.NoteThrower(true, 5);
            DebugActions.NoteHeatSwitch(false, 6);
            recorder.IsRecording = true;
            recorder.NoteToolsOnAtStart(null, 100);
            Assert.Equal("DebugAction:heat-generation@100 DebugAction:object-thrower@100",
                string.Join(" ", Tools().Split(' ').OrderBy(t => t, StringComparer.Ordinal)));
            rec.ToolUses = null;
            DebugActions.NoteThrower(false, 110);
            DebugActions.NoteHeatSwitch(true, 111);
            recorder.NoteToolsOnAtStart(null, 120);
            Assert.Equal("", Tools());
            DebugActions.NoteThrower(true, 130);
            Assert.Equal("DebugAction:object-thrower@130", Tools());
        }

        /// <summary>
        /// KSP's debug menu opens at the main menu too, where its clock throws. A race left for the main menu is
        /// still armed; in single player the switches of KSP's own pages must not throw either.
        /// </summary>
        [Fact]
        public void AtTheMainMenu_APressThrowsNothing_AndTheNextOneInAGameStillMarks()
        {
            Assert.Null(HighLogic.CurrentGame);
            recorder.IsRecording = false;
            Func<Type, string, object[], object> patch = (type, name, args) =>
                type.GetMethod(name, BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, args);
            foreach (object target in (System.Collections.IEnumerable)patch(typeof(DebugActionPressPatch), "TargetMethods", null))
                Assert.NotNull(target);
            MethodBase load = DebugActionPressPatch.Resolve(new List<string>()).First(h => h.Value == DebugActions.PhysicsLoad).Key;
            var args = new object[] { load, null, null };
            patch(typeof(DebugActionPressPatch), "Prefix", args);
            Assert.NotNull(args[2]);
            Assert.Null(patch(typeof(DebugActionPressPatch), "Finalizer", new[] { null, args[2] }));
            Press(DebugActions.MaxExperience, DebugActionPressPatch.ReadClock());
            patch(typeof(DebugObjectThrowerPatch), "Postfix", new object[] { true });
            patch(typeof(DebugHeatSwitchPatch), "Postfix", new object[] { false });
            Assert.Equal("", Marks());
            Assert.Equal(new[] { DebugActions.ObjectThrower, DebugActions.HeatGeneration }, DebugActions.LeftOn());

            Press(DebugActions.MaxTech, 50);
            Assert.Equal("debug-progression:max-tech@50", Marks());
        }

        /// <summary>Just after a rewind to a launch the ledger dates a row of no flight later than the clock, and the
        /// board drops a milestone by its row's date.</summary>
        [Fact]
        public void ACompletion_HasTheDateOfItsLedgerRow()
        {
            GameStateRecorder.TagResolverForTesting = () => "";
            try
            {
                recorder.IsRecording = false;
                LedgerHeldWindow.SetAtRewind(985, 1000, double.NaN);
                var row = new GameAction { UT = 990 };
                Assert.True(LedgerHeldWindow.StampKscOriginRow(row, "test"));
                Assert.Equal(row.UT, DebugMilestoneCompletePatch.RowDate(990));
                Assert.Equal(1001, DebugMilestoneCompletePatch.RowDate(1001));
                GameStateRecorder.TagResolverForTesting = () => "live";
                Assert.Equal(990, DebugMilestoneCompletePatch.RowDate(990));
            }
            finally
            {
                GameStateRecorder.TagResolverForTesting = null;
                LedgerHeldWindow.ResetForTesting();
            }
        }

        // ------------------------------------------------------------------ KSP's own methods

        /// <summary>A handler this KSP does not have, or has twice, would never be told of.</summary>
        [Fact]
        public void EveryHandler_IsThere_AndNoneIsWhatTheMissionBuilderCallsToo()
        {
            var missing = new List<string>();
            Dictionary<MethodBase, string> found = DebugActionPressPatch.Resolve(missing);
            Assert.Empty(missing);
            Assert.Equal(DebugActionPressPatch.Handlers.Sum(h => h.Value.Length / 2), found.Count);
            Assert.DoesNotContain(found.Keys, m => m.DeclaringType == typeof(ResearchAndDevelopment) || m.DeclaringType == typeof(ProgressNode));
        }

        [Theory]
        [InlineData(true, Contract.State.Active, Contract.State.Completed, "contract-complete")]
        [InlineData(true, Contract.State.Active, Contract.State.Active, null)] // refused
        [InlineData(true, Contract.State.Offered, Contract.State.Active, "contract-accept")]
        [InlineData(true, Contract.State.Completed, Contract.State.Completed, null)]
        [InlineData(false, Contract.State.Active, Contract.State.Cancelled, "contract-cancel")]
        [InlineData(false, Contract.State.Offered, Contract.State.Declined, "contract-decline")]
        [InlineData(false, Contract.State.Offered, Contract.State.Offered, null)]
        [InlineData(false, Contract.State.Completed, Contract.State.Completed, "contract-remove")]
        public void AContractsButton_IsNamedByWhatItDid(bool left, Contract.State before, Contract.State after, string mark)
        {
            Assert.Equal(mark, DebugActionPressPatch.ContractMark(left, before, after));
        }

        /// <summary>Each end of a recording looks once more, before the recorder forgets that it records.</summary>
        [Fact]
        public void TheSitesThatLook()
        {
            string root = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "..", "Source", "Parsek"));
            Func<string, string> source = file => Regex.Replace(SourceScanText.StripCSharpComments(
                SourceTextCache.ReadAllText(Path.Combine(root, file.Replace('/', Path.DirectorySeparatorChar)))), @"\s+", " ");
            Assert.Contains("EndToolLooks(stopUT); Patches.PhysicsFramePatch.ActiveRecorder = null; UnsubscribePartEvents(); IsRecording = false;",
                source("Recording/FlightRecorder.StopAndFinalize.cs"));
            Assert.Contains("EndToolLooks(vesselSwitchStopUT); Patches.PhysicsFramePatch.ActiveRecorder = null; UnsubscribePartEvents(); IsRecording = false;",
                source("Recording/FlightRecorder.cs"));
            Assert.Contains("recorder?.TickToolLook(Time.realtimeSinceStartup);", source("Controllers/ParsekFlight.cs"));
            string loads = source("Controllers/ParsekScenario.OffTimeline.cs");
            Assert.Equal(2, Regex.Matches(loads, @"if \(RaceGate\.HasRaceMark\) CheatSwitchMemory\.Remember\(\); OffTimelineMode\.Enter\(").Count);
            Assert.Equal(2, Regex.Matches(loads, @"CheatSwitchMemory\.PutBack\(").Count);
            Assert.Contains("OffTimelineMode.Clear(\"main-menu\"); CheatSwitchMemory.PutBack(\"main-menu\");", source("Controllers/ParsekScenario.SceneTransitions.cs"));
        }

        // ------------------------------------------------------------------ practice

        [Fact]
        public void TheSwitches_AreAfterTheTestModeAsBeforeIt()
        {
            var values = new Dictionary<string, bool> { { "InfinitePropellant", false }, { "NoCrashDamage", true }, { "BiomesVisible", false } };
            CheatSwitchMemory.ReadForTesting = () => new Dictionary<string, bool>(values);
            CheatSwitchMemory.WriteForTesting = (name, value) => values[name] = value;
            CheatSwitchMemory.PutBack("nothing-kept");
            CheatSwitchMemory.Remember();
            values["InfinitePropellant"] = true;
            // A later save of the same practice is loaded.
            CheatSwitchMemory.Remember();
            values["NoCrashDamage"] = false;
            CheatSwitchMemory.PutBack("off-timeline-return");
            Assert.Equal(new[] { false, true, false }, values.Values);
            Assert.Contains(logLines, l => l.Contains("[INFO][OffTimeline] Cheat switches put back as before the test mode: InfinitePropellant=False,NoCrashDamage=True at=off-timeline-return"));
            values["InfinitePropellant"] = true;
            CheatSwitchMemory.PutBack("again");
            Assert.True(values["InfinitePropellant"]);
        }

        [Fact]
        public void KspsOwnSwitches_GoBack()
        {
            CheatSwitchMemory.Remember();
            CheatOptions.InfiniteElectricity = true;
            try
            {
                CheatSwitchMemory.PutBack("off-timeline-return");
                Assert.False(CheatOptions.InfiniteElectricity);
            }
            finally
            {
                CheatOptions.InfiniteElectricity = false;
            }
        }
    }
}
