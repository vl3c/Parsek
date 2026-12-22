using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The load-fault hold (todo COLD-LOAD-FAULT-SAVES-EMPTY-CAREER): a Cold <c>OnLoad</c> that
    /// throws before every save-scoped store has loaded holds the save, and every later
    /// <c>OnSave</c> writes back the PARSEK node that load was handed, verbatim, until a load
    /// from the main menu loads it cleanly. A throw after the last store loaded does not hold.
    /// Runs the real OnLoad headless and throws through the step recorder's phase seam
    /// (<see cref="StepRecorder.ThrowAtPhase"/>), then runs the real OnSave.
    /// </summary>
    public partial class ParsekScenarioOnLoadStepOrderTests
    {
        /// <summary>Every phase a Cold load enters before its last store (the routes) loads,
        /// from before the classification to the routes phase itself.</summary>
        public static IEnumerable<object[]> PhasesBeforeTheLastStoreLoads()
        {
            foreach (string phase in new[]
            {
                "settings", "save-scoped-reset", "crew-groups", "refly-state-load",
                "stock-pool-reference-load", "rescue-accept-deferrals-load", "in-session-staged-handoff",
                "pre-parsek-backup", "game-state-recorder", "initial-baseline", "cold-start",
                "stale-pending-discard", "vessel-names", "recording-trees", "missions",
                "uninstall-gap-detect", "cold-active-tree-restore", "milestones", "ledger-load", "routes",
            })
                yield return new object[] { phase };
        }

        /// <summary>Phases a Cold load enters after every store loaded.</summary>
        public static IEnumerable<object[]> PhasesAfterTheLastStoreLoaded()
        {
            foreach (string phase in new[] { "route-loop-reconcile", "optimization", "rewind-point-reap" })
                yield return new object[] { phase };
        }

        // catches: a Cold load that throws after the save-scoped reset leaving the ledger,
        // events, milestones, kerbal slots, staging rows and routes empty or half loaded, and the
        // next OnSave writing those over the save (and its mirror files).
        [Theory]
        [MemberData(nameof(PhasesBeforeTheLastStoreLoads))]
        public void AColdLoadThatThrowsBeforeItsLastStoreLoads_HoldsTheSave_AndSavesTheLoadedNodeVerbatim(string phase)
        {
            using (var fixture = new LoadFaultFixture(this))
            {
                ConfigNode loaded = PopulatedSaveNode();
                string loadedText = loaded.ToString();

                FaultRun run = fixture.RunColdLoad(phase, loaded.CreateCopy(), saveAfter: true);

                Assert.True(run.Threw, phase + ": the injected fault did not reach OnLoad's caller");
                Assert.Contains("throw at " + phase, run.Steps);
                Assert.True(PreParsekBackup.IsHoldActiveFor(fixture.SaveFolder), phase + ": hold not armed");
                Assert.Equal(PreParsekBackup.HoldKind.LoadFault, PreParsekBackup.HeldKind);
                Assert.Contains("seam ParsekHarmony.QueueNoticeForSettledScene", run.Steps);
                Assert.Contains(logLines, l => l.Contains("[WARN][Scenario]")
                    && l.Contains("OnLoad threw (phase=")
                    && l.Contains("before every save-scoped store loaded: holding the save"));
                Assert.Contains(logLines, l => l.Contains("[WARN][Backup]")
                    && l.Contains("Load-fault hold armed: save='" + fixture.SaveFolder + "'"));
                Assert.EndsWith(" status=exception-held", run.Timing);

                // Every later save of this save writes the node the load was handed, all of it.
                Assert.Equal(loadedText, run.Written.ToString());
                Assert.Contains(logLines, l => l.Contains("[Scenario]")
                    && l.Contains("OnSave: load-fault hold - wrote the loaded Parsek node back verbatim"));
                // The mirror files are not written either: the save wrote nothing of its own.
                Assert.DoesNotContain(logLines, l => l.Contains("OnSave: saving ") && l.Contains("committed recordings"));
            }
        }

        [Theory]
        [MemberData(nameof(PhasesAfterTheLastStoreLoaded))]
        public void AColdLoadThatThrowsAfterEveryStoreLoaded_DoesNotHoldTheSave(string phase)
        {
            using (var fixture = new LoadFaultFixture(this))
            {
                FaultRun run = fixture.RunColdLoad(phase, PopulatedSaveNode(), saveAfter: false);

                Assert.True(run.Threw);
                Assert.Contains("throw at " + phase, run.Steps);
                Assert.False(PreParsekBackup.IsAnyHoldArmed);
                Assert.DoesNotContain("seam ParsekHarmony.QueueNoticeForSettledScene", run.Steps);
                Assert.Contains(logLines, l => l.Contains("[INFO][Scenario]")
                    && l.Contains("OnLoad threw (phase=")
                    && l.Contains("no load-fault hold, every save-scoped store had loaded"));
                Assert.EndsWith(" status=exception", run.Timing);
            }
        }

        // catches: a held save whose next scene load (in-session) runs Parsek again over the
        // half-loaded stores, or whose trip to the main menu never lets a clean load retry.
        [Fact]
        public void AHeldSave_StaysInertOnItsNextLoad_AndAMainMenuLoadRetriesAndClearsIt()
        {
            using (var fixture = new LoadFaultFixture(this))
            {
                ConfigNode loaded = PopulatedSaveNode();
                string loadedText = loaded.ToString();
                FaultRun run = fixture.RunColdLoad("ledger-load", loaded, saveAfter: true);
                Assert.True(PreParsekBackup.IsHoldActiveFor(fixture.SaveFolder));

                // The next scene's load of the same save: inert, the node passes through.
                var next = new ParsekScenario();
                ParsekScenario.SetInstanceForTesting(next);
                logLines.Clear();
                next.OnLoad(run.Written.CreateCopy());
                ConfigNode written = fixture.NewSaveTarget();
                next.OnSave(written);
                next.OnDestroy();
                Assert.True(PreParsekBackup.IsHoldActiveFor(fixture.SaveFolder));
                Assert.Equal(loadedText, written.ToString());
                Assert.Contains(logLines, l => l.Contains("[Scenario]")
                    && l.Contains("OnLoad: load-fault hold - Parsek node kept verbatim"));
                // The gate every Parsek surface asks keeps the held save inert, and says why.
                Assert.True(ParsekGameModeGate.CheckInert("LoadFaultHoldTest"));
                Assert.StartsWith("Parsek inert: save '" + fixture.SaveFolder + "' did not finish loading",
                    ParsekGameModeGate.FormatBackupHoldLogLine(
                        fixture.SaveFolder, GameScenes.SPACECENTER, "site", PreParsekBackup.HeldKind));

                // A load from the main menu clears the hold and loads the save again.
                StaticField("initialLoadDone").SetValue(null, false);
                StaticField("lastSaveFolder").SetValue(null, null);
                var retry = new ParsekScenario();
                ParsekScenario.SetInstanceForTesting(retry);
                logLines.Clear();
                retry.OnLoad(written.CreateCopy());
                retry.OnDestroy();
                Assert.False(PreParsekBackup.IsAnyHoldArmed);
                Assert.Contains(logLines, l => l.Contains("[Backup]")
                    && l.Contains("Load-fault hold cleared: save='" + fixture.SaveFolder
                        + "' reason=fresh load from the main menu: retrying the load"));
                Assert.Contains(logLines, l => l.Contains("OnLoad: every save-scoped store loaded (cold)"));
            }
        }

        // catches: the seam's one-shot load fault (LoadGame loadFault=<phase>, the LFH-1 lane)
        // that does not throw in the real OnLoad, throws without holding the save, survives into
        // a later load, or is kept by a held load instead of dropped.
        [Fact]
        public void TheSeamLoadFault_ThrowsEnteringItsPhaseOnce_HoldsTheSave_AndTheMainMenuRetryLoadsCleanly()
        {
            using (var fixture = new LoadFaultFixture(this))
            {
                try
                {
                    ConfigNode loaded = PopulatedSaveNode();
                    string loadedText = loaded.ToString();
                    Assert.True(PreParsekBackup.ArmAutomationLoadFault(
                        "ledger-load", true, "LoadGame loadFault=ledger-load"));

                    FaultRun run = fixture.RunColdLoad(null, loaded.CreateCopy(), saveAfter: true);

                    Assert.True(run.Threw, "the seam's load fault did not reach OnLoad's caller");
                    Assert.Null(PreParsekBackup.AutomationLoadFaultPhaseForTesting);
                    Assert.True(PreParsekBackup.IsHoldActiveFor(fixture.SaveFolder));
                    Assert.Equal(PreParsekBackup.HoldKind.LoadFault, PreParsekBackup.HeldKind);
                    Assert.Contains(logLines, l => l.Contains("[INFO][Backup]")
                        && l.Contains("Load fault taken by this OnLoad: it throws entering phase=ledger-load"));
                    Assert.Contains(logLines, l => l.Contains("[WARN][Scenario]")
                        && l.Contains("Load fault fired by the automation seam: OnLoad throws entering phase=ledger-load"));
                    Assert.Contains(logLines, l => l.Contains("[WARN][Scenario]")
                        && l.Contains("OnLoad threw (phase=ledger-load kind=Cold fault=InvalidOperationException) "
                            + "before every save-scoped store loaded: holding the save"));
                    Assert.Contains(logLines, l => l.Contains("[WARN][Backup]")
                        && l.Contains("Load-fault hold armed: save='" + fixture.SaveFolder
                            + "' reason=cold-load-fault:ledger-load"));
                    Assert.Contains(logLines, l => l.Contains("Load phases: kind=Cold status=exception-held")
                        && l.EndsWith(" injectedFault=ledger-load:fired", StringComparison.Ordinal));
                    Assert.EndsWith(" status=exception-held", run.Timing);
                    Assert.Equal(loadedText, run.Written.ToString());
                    Assert.Contains(logLines, l => l.Contains(
                        "OnSave: load-fault hold - wrote the loaded Parsek node back verbatim (5 entries)"));

                    // An in-session load of the held save stays inert and drops a fault armed for it.
                    Assert.True(PreParsekBackup.ArmAutomationLoadFault("routes", true, "test"));
                    var next = new ParsekScenario();
                    ParsekScenario.SetInstanceForTesting(next);
                    logLines.Clear();
                    next.OnLoad(run.Written.CreateCopy());
                    next.OnDestroy();
                    Assert.True(PreParsekBackup.IsHoldActiveFor(fixture.SaveFolder));
                    Assert.Null(PreParsekBackup.AutomationLoadFaultPhaseForTesting);
                    Assert.Contains(logLines, l => l.Contains("[WARN][Backup]")
                        && l.Contains("Load fault disarmed unused (phase=routes)"));

                    // The load from the main menu clears the hold; the fault was one-shot, so the
                    // retry loads every store.
                    StaticField("initialLoadDone").SetValue(null, false);
                    StaticField("lastSaveFolder").SetValue(null, null);
                    var retry = new ParsekScenario();
                    ParsekScenario.SetInstanceForTesting(retry);
                    logLines.Clear();
                    retry.OnLoad(run.Written.CreateCopy());
                    retry.OnDestroy();
                    Assert.False(PreParsekBackup.IsAnyHoldArmed);
                    Assert.Contains(logLines, l => l.Contains("Load-fault hold cleared: save='" + fixture.SaveFolder
                        + "' reason=fresh load from the main menu: retrying the load"));
                    Assert.Contains(logLines, l => l.Contains("OnLoad: every save-scoped store loaded (cold)"));
                    Assert.DoesNotContain(logLines, l => l.Contains("Load fault fired by the automation seam"));
                    Assert.DoesNotContain(logLines, l => l.Contains("injectedFault="));
                }
                finally
                {
                    PreParsekBackup.ResetHoldForTesting();
                }
            }
        }

        // catches: an injected fault that fires twice, on a phase it was not armed for, or that a
        // load which never reaches its phase reports as fired.
        [Fact]
        public void OnLoadContext_ThrowsOnlyEnteringTheArmedPhase_AndTracesWhetherItFired()
        {
            try
            {
                PreParsekBackup.ResetHoldForTesting();
                var quiet = new ParsekScenario.OnLoadContext(new ConfigNode("SCENARIO"), null);
                quiet.Phase = "ledger-load";
                Assert.Null(quiet.InjectedFaultPhase);
                Assert.DoesNotContain("injectedFault=", quiet.FormatPhaseTrace());

                Assert.True(PreParsekBackup.ArmAutomationLoadFault("routes", true, "test"));
                var missed = new ParsekScenario.OnLoadContext(new ConfigNode("SCENARIO"), null);
                Assert.Null(PreParsekBackup.AutomationLoadFaultPhaseForTesting);
                missed.Phase = "entry";
                missed.Phase = "ledger-load";
                Assert.EndsWith("] injectedFault=routes:not-reached", missed.FormatPhaseTrace());

                Assert.True(PreParsekBackup.ArmAutomationLoadFault("routes", true, "test"));
                var hit = new ParsekScenario.OnLoadContext(new ConfigNode("SCENARIO"), null);
                hit.Phase = "ledger-load";
                var ex = Assert.Throws<InvalidOperationException>(() => hit.Phase = "routes");
                Assert.Equal(ParsekScenario.OnLoadContext.InjectedLoadFaultMessagePrefix + "routes)", ex.Message);
                Assert.Equal("routes", hit.Phase);
                Assert.True(hit.InjectedFaultFired);
                hit.Phase = "routes"; // fired once: no second throw
                Assert.EndsWith("] injectedFault=routes:fired", hit.FormatPhaseTrace());
            }
            finally
            {
                PreParsekBackup.ResetHoldForTesting();
            }
        }

        [Fact]
        public void DecideLoadFaultHold_HoldsOnlyAColdLoadThatThrewBeforeItsLastStore()
        {
            Assert.Equal(ParsekScenario.LoadFaultHoldDecision.Hold,
                ParsekScenario.DecideLoadFaultHold(true, EarlyLoadKind.Cold, true, false));
            Assert.Equal(ParsekScenario.LoadFaultHoldDecision.NoHoldStoresLoaded,
                ParsekScenario.DecideLoadFaultHold(true, EarlyLoadKind.Cold, true, true));
            Assert.Equal(ParsekScenario.LoadFaultHoldDecision.NoHoldNotCold,
                ParsekScenario.DecideLoadFaultHold(true, EarlyLoadKind.InSession, true, false));
            Assert.Equal(ParsekScenario.LoadFaultHoldDecision.NoHoldNotCold,
                ParsekScenario.DecideLoadFaultHold(true, EarlyLoadKind.PlainRewind, false, false));
            // Before the classification: a load that would have been Cold holds (its stores
            // are still the last save's or empty); an in-session one does not.
            Assert.Equal(ParsekScenario.LoadFaultHoldDecision.Hold,
                ParsekScenario.DecideLoadFaultHold(false, default(EarlyLoadKind), false, false));
            Assert.Equal(ParsekScenario.LoadFaultHoldDecision.NoHoldNotCold,
                ParsekScenario.DecideLoadFaultHold(false, default(EarlyLoadKind), true, false));
        }

        /// <summary>A PARSEK node with values and child nodes the loaders read and ignore,
        /// a format stamp and an empty route store, in the order stock writes it.</summary>
        private static ConfigNode PopulatedSaveNode()
        {
            var node = new ConfigNode("SCENARIO");
            node.AddValue("name", "ParsekScenario");
            node.AddValue("scene", "7, 8, 5, 6");
            node.AddValue("parsekSaveFormat", "1");
            node.AddValue("futureScenarioKey", "kept as written");
            ConfigNode future = node.AddNode("FUTURE_STORE");
            future.AddValue("a", "1");
            future.AddNode("CHILD").AddValue("b", "two");
            node.AddNode("ROUTES");
            node.AddNode("ANOTHER_FUTURE_STORE").AddValue("rows", "3");
            return node;
        }

        private sealed class FaultRun
        {
            internal List<string> Steps;
            internal bool Threw;
            internal ConfigNode Written;
            internal string Timing;
        }

        /// <summary>Owns the save folder, the gate overrides and the notice seam for one fact.</summary>
        private sealed class LoadFaultFixture : IDisposable
        {
            private readonly ParsekScenarioOnLoadStepOrderTests owner;
            private readonly HighLogic priorHighLogic;
            private readonly object priorLastSaveFolder;
            private readonly string saveRoot;
            internal readonly string SaveFolder;

            internal LoadFaultFixture(ParsekScenarioOnLoadStepOrderTests owner)
            {
                this.owner = owner;
                // HighLogic.SaveFolder reads and writes HighLogic.fetch, which is null headless.
                priorHighLogic = HighLogic.fetch;
                HighLogic.fetch = BackgroundRecorderCharacterizationSupport.Alive<HighLogic>();
                priorLastSaveFolder = StaticField("lastSaveFolder").GetValue(null);
                SaveFolder = "parsek-loadfault-" + Guid.NewGuid().ToString("N");
                saveRoot = Path.Combine(Path.GetTempPath(), SaveFolder);
                Directory.CreateDirectory(saveRoot);
                HighLogic.SaveFolder = SaveFolder;
                RecordingPaths.SaveRootOverrideForTesting = saveRoot;
                ParsekGameModeGate.ResetForTesting();
                ParsekGameModeGate.ModeOverrideForTesting = Game.Modes.CAREER;
                ParsekGameModeGate.SceneOverrideForTesting = GameScenes.SPACECENTER;
                // QueueNoticeForSettledScene starts a Unity coroutine: swapped where the hold posts it.
                owner.harmony.Patch(
                    AccessTools.Method(typeof(ParsekScenario), "EnterLoadFaultHold"),
                    transpiler: new HarmonyMethod(typeof(StepRecorder), nameof(StepRecorder.TranspileNoticeSeam)));
            }

            internal ConfigNode NewSaveTarget()
            {
                // What stock's ScenarioModule.Save writes before OnSave.
                var target = new ConfigNode("SCENARIO");
                target.AddValue("name", "ParsekScenario");
                target.AddValue("scene", "7, 8, 5, 6");
                return target;
            }

            internal FaultRun RunColdLoad(string throwAtPhase, ConfigNode saveNode, bool saveAfter)
            {
                ResetStatics();
                StaticField("initialLoadDone").SetValue(null, false);
                StaticField("lastSaveFolder").SetValue(null, null);
                InstallPlanetarium(100.0);
                HighLogic.CurrentGame = null;
                FlightDriver.StartupBehaviour = FlightDriver.StartupBehaviours.RESUME_SAVED_FILE;
                HighLogic.LoadedScene = GameScenes.SPACECENTER;
                StaticField("lastOnSaveScene").SetValue(null, GameScenes.SPACECENTER);

                var instance = new ParsekScenario();
                ParsekScenario.SetInstanceForTesting(instance);
                owner.logLines.Clear();
                var run = new FaultRun { Steps = new List<string>() };
                StepRecorder.Steps = run.Steps;
                StepRecorder.ThrowAtPhase = throwAtPhase;
                try
                {
                    instance.OnLoad(saveNode);
                }
                catch (InvalidOperationException ex)
                    when (ex.Message.StartsWith(StepRecorder.InjectedFaultPrefix, StringComparison.Ordinal)
                          || ex.Message.StartsWith(
                              ParsekScenario.OnLoadContext.InjectedLoadFaultMessagePrefix, StringComparison.Ordinal))
                {
                    run.Threw = true;
                }
                finally
                {
                    StepRecorder.Steps = null;
                    StepRecorder.ThrowAtPhase = null;
                }
                string timing = owner.logLines.LastOrDefault(l => l.Contains("[Diagnostics] OnLoad: "));
                run.Timing = "timing " + TimingTail(timing);
                try
                {
                    if (saveAfter)
                    {
                        run.Written = NewSaveTarget();
                        instance.OnSave(run.Written);
                    }
                }
                finally
                {
                    instance.OnDestroy();
                }
                return run;
            }

            public void Dispose()
            {
                StepRecorder.ThrowAtPhase = null;
                ParsekGameModeGate.ResetForTesting();
                RecordingPaths.SaveRootOverrideForTesting = null;
                HighLogic.fetch = priorHighLogic;
                StaticField("lastSaveFolder").SetValue(null, priorLastSaveFolder);
                StaticField("initialLoadDone").SetValue(null, false);
                ResetStatics();
                try { Directory.Delete(saveRoot, true); } catch { }
            }
        }
    }
}
