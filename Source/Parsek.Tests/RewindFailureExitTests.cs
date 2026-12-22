using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.Serialization;
using HarmonyLib;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// What a rewind does when the save file is held by another program, and what a Re-Fly that
    /// fails after its load leaves behind (todo REWIND-FAILURE-LEFTOVERS).
    /// </summary>
    [Collection("Sequential")]
    public class RewindFailureExitTests : IDisposable
    {
        private const BindingFlags S = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
        private readonly Harmony harmony = new Harmony("parsek.tests.rewindfailure." + Guid.NewGuid().ToString("N"));
        private readonly List<string> logLines = new List<string>();
        private static readonly List<string> Messages = new List<string>();
        private static int saveAttempts;
        private static int recalculations;
        private static int sceneLoads;
        private static readonly List<string> IdTableSteps = new List<string>();
        private readonly string saveDir;
        private string PersistentPath => Path.Combine(saveDir, "persistent.sfs");

        public RewindFailureExitTests()
        {
            Reset();
            ParsekLog.TestSinkForTesting = l => logLines.Add(l);
            ParsekLog.ScreenMessageSinkForTesting = (msg, _) => Messages.Add(msg);
            saveDir = Path.Combine(Path.GetTempPath(), "parsek_rwfail_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(saveDir, "Parsek", "Saves"));
        }

        public void Dispose()
        {
            harmony.UnpatchAll(harmony.Id);
            Reset();
            try { Directory.Delete(saveDir, true); } catch (IOException) { }
        }

        private static void Reset()
        {
            ParsekLog.ResetTestOverrides();
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            ParsekScenario.ResetInstanceForTesting();
            RecordingPaths.SaveRootOverrideForTesting = null;
            PlaybackScopeTracker.ResetForTesting();
            ClaimedVesselHoldGhost.ResetRewindSaveVesselsForTesting();
            RewindContext.ResetForTesting();
            RewindInvokeContext.Clear();
            RewindInvoker.RealtimeSecondsForTesting = null;
            RewindInvoker.FlightReadyProbeOverrideForTesting = null;
            RewindLauncher.RewindWritePersistentForTesting = null;
            SceneExitInterceptor.ResetTestOverrides();
            IdTableSteps.Clear();
            Messages.Clear();
            saveAttempts = 0;
            recalculations = 0;
            sceneLoads = 0;
        }

        private void Prefix(MethodInfo target, string name)
        {
            Assert.NotNull(target);
            harmony.Patch(target, prefix: new HarmonyMethod(typeof(RewindFailureExitTests).GetMethod(name, S)));
        }

        // ---------- a Re-Fly that fails after its load

        public static bool NoteError(string message) { Messages.Add(message); return false; }
        public static bool NoteRecalculation() { recalculations++; return false; }

        private void WatchTheFailureExit()
        {
            Prefix(typeof(RewindInvoker).GetMethod("ShowUserError", S), nameof(NoteError));
            Prefix(typeof(RewindInvoker).GetMethod("RecalculateLedgerAfterInvokeLoad", S), nameof(NoteRecalculation));
        }

        // Runs the wait coroutine to its end at a fixed frame rate; returns the frames it waited.
        private static int RunWait(Action action, double secondsPerFrame)
        {
            int frames = 0;
            RewindInvoker.RealtimeSecondsForTesting = () => 100.0 + frames * secondsPerFrame;
            var it = (IEnumerator)typeof(RewindInvoker).GetMethod("WaitForFlightReadyAndInvoke", S)
                .Invoke(null, new object[] { action, null, default(RewindInvoker.ReFlySlotPidSets), 50.0 });
            while (it.MoveNext()) frames++;
            return frames;
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void ReFlyThatFailsAfterItsLoad_TellsThePlayerAndRecalculates(bool timeout)
        {
            WatchTheFailureExit();
            RewindInvokeContext.Pending = true;
            RewindInvoker.FlightReadyProbeOverrideForTesting = () => !timeout;

            RunWait(() => throw new InvalidOperationException("injected"), 1.0 / 60);

            string message = Assert.Single(Messages);
            Assert.StartsWith("Rewind failed: ", message);
            Assert.Equal(1, recalculations);
            Assert.False(RewindInvokeContext.Pending);
        }

        [Fact]
        public void ReFlyWhoseFlightBecomesReady_ReportsNothing()
        {
            WatchTheFailureExit();
            RewindInvoker.FlightReadyProbeOverrideForTesting = () => true;
            bool ran = false;
            Assert.Equal(0, RunWait(() => ran = true, 1.0 / 60));
            Assert.True(ran);
            Assert.Empty(Messages);
            Assert.Equal(0, recalculations);
        }

        [Theory]
        [InlineData(1.0 / 120, 1200)] // a fast screen still waits 10 s
        [InlineData(1.0, 300)]        // slow loading frames still get 300 of them
        public void TheWaitForTheFlight_LastsTenSecondsAndThreeHundredFrames(double secondsPerFrame, int expected)
        {
            WatchTheFailureExit();
            RewindInvoker.FlightReadyProbeOverrideForTesting = () => false;
            Assert.InRange(RunWait(() => { }, secondsPerFrame), expected, expected + 1);
        }

        public static bool Throw() { throw new InvalidOperationException("injected"); }

        // The strip fails headless (no FlightGlobals), as it would on a load with a missing vessel;
        // the other two rows make the strip, or the bundle restore before it, throw.
        [Theory]
        [InlineData("vessel missing", "Rewind failed: selected vessel not present")]
        [InlineData("strip throws", "Rewind failed: post-load strip error (injected)")]
        [InlineData("restore throws", "Rewind failed: reconcile error (injected)")]
        public void ReFlyWhoseStripOrRestoreFails_UsesTheSameExit(string failure, string expectedMessage)
        {
            WatchTheFailureExit();
            if (failure == "strip throws")
                Prefix(typeof(PostLoadStripper).GetMethod("Strip", S, null,
                    new[] { typeof(RewindPoint), typeof(int), typeof(bool) }, null), nameof(Throw));
            if (failure == "restore throws")
            {
                Prefix(System.Linq.Enumerable.Single(typeof(ReconciliationBundle).GetMethods(S),
                    m => m.Name == "Restore" && m.GetParameters().Length == 6), nameof(Throw));
                RewindInvokeContext.HasCapturedBundle = true;
            }
            var slot = new ChildSlot { SlotIndex = 0, OriginChildRecordingId = "probe" };
            ParsekScenario.SetInstanceForTesting(new ParsekScenario { RewindPoints = new List<RewindPoint>() });
            RewindInvokeContext.Pending = true;
            RewindInvokeContext.SessionId = "sess_strip";
            RewindInvokeContext.Selected = slot;
            RewindInvokeContext.RewindPoint = new RewindPoint
            {
                RewindPointId = "rp_strip", UT = 42.0, ChildSlots = new List<ChildSlot> { slot },
            };
            CaptureOneClaimedVessel();
            RewindInvoker.FlightReadyProbeOverrideForTesting = () => true;

            RewindInvoker.ConsumePostLoad();

            Assert.StartsWith(expectedMessage, Assert.Single(Messages));
            Assert.Equal(1, recalculations);
            Assert.False(RewindInvokeContext.Pending);
            if (failure == "restore throws")
                return;
            Assert.Equal(0, ClaimedVesselHoldGhost.RewindSaveVesselCount);
            Assert.Contains(logLines, l => l.Contains("Rewind-save copies dropped: count=1 reason=refly-start"));
        }

        // The session is live once the marker is written: a later step's throw is not a failed rewind.
        [Fact]
        public void AStepAfterTheMarkerThatThrows_IsLoggedAndNothingIsReported()
        {
            WatchTheFailureExit();
            RewindInvoker.FlightReadyProbeOverrideForTesting = () => true;
            bool nextRan = false;
            RunWait(() =>
            {
                RewindInvoker.RunStepOfLiveSession("Probe step", () => throw new InvalidOperationException("injected"));
                RewindInvoker.RunStepOfLiveSession("Next step", () => nextRan = true);
            }, 1.0 / 60);
            Assert.True(nextRan);
            Assert.Empty(Messages);
            Assert.Equal(0, recalculations);
            Assert.Contains(logLines, l => l.Contains("[WARN]") && l.Contains("Probe step threw") && l.Contains("injected"));
        }

        [Fact]
        public void EveryWorldStepAfterTheMarker_RunsAsAStepOfTheLiveSession()
        {
            string body = RewindPointSurvivesRewindTests.MethodBody(
                RewindPointSurvivesRewindTests.ReadSource("Rewind/RewindInvoker.StripActivate.cs"),
                "private static void RunStripActivateMarker(");
            string after = body.Substring(body.IndexOf("ReconcileRestoredWorldAtReFlyStart(", StringComparison.Ordinal));
            Assert.DoesNotContain("FailAfterLoad(", after);
            foreach (string step in new[]
            {
                "ParsekScenario.ApplyRestoredWorldStaleVessels(", "ParsekScenario.ApplyUnrecordedWorldVessels(",
                "ParsekScenario.ApplyRestoredWorldCarry(", "StripPreExistingDebrisForInPlaceContinuation(",
                "ForceStageManagerRebuildAfterReFlyLoad(", "WarnOnLeftAloneNameCollisions(",
                "VesselNameLiveSync.OnReFlyStripComplete(",
            })
            {
                Assert.True(System.Text.RegularExpressions.Regex.IsMatch(after,
                    @"RunStepOfLiveSession\(""[^""]+"",\s*\(\)\s*=>\s*" + System.Text.RegularExpressions.Regex.Escape(step)),
                    step + " is not guarded");
            }
        }

        private static void CaptureOneClaimedVessel()
        {
            var flightState = new ConfigNode("FLIGHTSTATE");
            flightState.AddNode("VESSEL").AddValue("persistentId", "4200");
            Assert.Equal(1, ClaimedVesselHoldGhost.CaptureRewindSaveVessels(flightState, new HashSet<uint> { 4200u }));
        }

        // ---------- the save file is in use

        public static bool FakeNode(ref ConfigNode __result) { __result = new ConfigNode("SCENARIO"); return false; }
        public static bool NoRefusal(ref string __result) { __result = null; return false; }
        public static bool LockedOnce(ref string __result)
        {
            saveAttempts++;
            if (saveAttempts == 1) throw new IOException("Sharing violation", unchecked((int)0x80070020));
            __result = "persistent";
            return false;
        }

        private void PatchPersistentWrite(string saveGamePrefix)
        {
            Prefix(typeof(ParsekScenario).GetMethod("TryLoadCarryForwardSourceParsekNode", S), nameof(FakeNode));
            Prefix(typeof(RevertInterceptor).GetMethod("FindParsekScenarioProtoNode", S), nameof(FakeNode));
            Prefix(typeof(RevertInterceptor).GetMethod("SpliceLiveParsekScenarioNode", S), nameof(NoRefusal));
            Prefix(typeof(GamePersistence).GetMethod("SaveGame",
                new[] { typeof(Game), typeof(string), typeof(string), typeof(SaveMode) }), saveGamePrefix);
        }

        public static bool LockedForGood(ref string __result)
        {
            saveAttempts++;
            throw new IOException("Sharing violation", unchecked((int)0x80070020));
        }
        public static bool OtherFailure(ref string __result)
        {
            saveAttempts++;
            throw new IOException("There is not enough space on the disk", unchecked((int)0x80070070));
        }

        private static Game BareGame()
        {
            var game = (Game)FormatterServices.GetUninitializedObject(typeof(Game));
            game.flightState = (FlightState)FormatterServices.GetUninitializedObject(typeof(FlightState));
            game.flightState.universalTime = 985.0;
            game.scenarios = new List<ProtoScenarioModule>();
            return game;
        }

        [Fact]
        public void PersistentFileLockedForAMoment_IsWrittenOnTheNextTry()
        {
            PatchPersistentWrite(nameof(LockedOnce));
            bool ok = RewindLauncher.WriteRewindGameAsPersistent(BareGame(), "probe", out bool saveFileInUse);
            Assert.Equal(2, saveAttempts);
            Assert.True(ok);
            Assert.False(saveFileInUse);
        }

        [Fact]
        public void PersistentFileLockedForGood_IsReportedAsInUse()
        {
            PatchPersistentWrite(nameof(LockedForGood));
            Assert.False(RewindLauncher.WriteRewindGameAsPersistent(BareGame(), "probe", out bool saveFileInUse));
            Assert.True(saveFileInUse);
            Assert.Equal(FileIOUtils.InPlaceSaveMaxAttempts, saveAttempts);
            Assert.False(RewindContext.RewindGameWrittenToPersistent);
        }

        [Fact]
        public void AnotherWriteFailure_IsNotRetriedAndNotInUse()
        {
            PatchPersistentWrite(nameof(OtherFailure));
            Assert.False(RewindLauncher.WriteRewindGameAsPersistent(BareGame(), "probe", out bool saveFileInUse));
            Assert.False(saveFileInUse);
            Assert.Equal(1, saveAttempts);
        }

        private FileStream HoldPersistentFile()
        {
            RecordingPaths.SaveRootOverrideForTesting = saveDir;
            File.WriteAllText(PersistentPath, "GAME { }");
            return new FileStream(PersistentPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        }

        private Recording StoredLaunch(string saveName)
        {
            File.WriteAllText(Path.Combine(saveDir, "Parsek", "Saves", saveName + ".sfs"),
                "GAME\n{\n\tversion = 1.12.5\n\tFLIGHTSTATE\n\t{\n\t\tversion = 1.12.5\n\t\tUT = 1000\n\t}\n}\n");
            return new Recording { RecordingId = "own", VesselName = "Owner", RewindSaveFileName = saveName };
        }

        // The check comes before the live Re-Fly session ends and before the rewind is armed.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void HeldSaveFile_RefusesTheRewindBeforeAnythingChanges(bool toCareerStart)
        {
            var marker = new ReFlySessionMarker { SessionId = "live", TreeId = "t", ActiveReFlyRecordingId = "fork" };
            var scenario = new ParsekScenario { ActiveReFlySessionMarker = marker };
            ParsekScenario.SetInstanceForTesting(scenario);
            Recording rec = StoredLaunch("parsek_rw_held");
            int version = RecordingStore.StateVersion;
            using (HoldPersistentFile())
            {
                if (toCareerStart)
                {
                    Assert.False(RewindLauncher.InitiateRewindToCareerStart("parsek_rw_held"));
                }
                else
                {
                    Assert.False(RewindLauncher.InitiateRewind(rec, out bool refusalAnnounced));
                    Assert.True(refusalAnnounced);
                    Assert.False(RewatchSession.ShouldPostRewindRefusedMessage(refusalAnnounced));
                }
            }

            Assert.Equal(RewindLauncher.SaveFileInUseMessage, Assert.Single(Messages));
            Assert.Same(marker, scenario.ActiveReFlySessionMarker);
            Assert.False(RewindContext.IsRewinding);
            Assert.Equal(version, RecordingStore.StateVersion);
            Assert.Equal("GAME { }", File.ReadAllText(PersistentPath));
            Assert.DoesNotContain(logLines, l => l.Contains("initiated to UT"));
            Assert.False(File.Exists(Path.Combine(saveDir, "parsek_rw_held.sfs")));
        }

        public static bool ParsedGame(ref Game __result) { __result = BareGame(); return false; }
        public static bool NoSceneLoad() { sceneLoads++; return false; }

        public static bool NoParsedGame(ref Game __result) { __result = null; return false; }

        // GamePersistence.LoadGame refills KSP's vessel id tables with the parsed save's rows, so
        // every stop after it rebuilds them; a stop before it (a damaged save) leaves them alone.
        // An earlier rewind's vessel copies survive every one of them.
        [Theory]
        [InlineData(nameof(ParsedGame), true)]
        [InlineData(nameof(NoParsedGame), true)]
        [InlineData(nameof(Throw), true)]
        [InlineData(null, false)]
        public void ARewindThatStopsAfterTheParse_RebuildsTheVesselIdTables(string loadGame, bool rebuilt)
        {
            RecordingPaths.SaveRootOverrideForTesting = saveDir;
            PatchPersistentWrite(nameof(LockedForGood));
            Prefix(typeof(HighLogic).GetMethod("LoadScene", new[] { typeof(GameScenes) }), nameof(NoSceneLoad));
            if (loadGame != null)
                Prefix(typeof(GamePersistence).GetMethod("LoadGame",
                    new[] { typeof(string), typeof(string), typeof(bool), typeof(bool) }), loadGame);
            VesselIdTables.ClearForTesting = () => IdTableSteps.Add("clear");
            VesselIdTables.RefillForTesting = why => IdTableSteps.Add("refill");
            CaptureOneClaimedVessel();
            Recording rec = StoredLaunch("parsek_rw_ids");
            if (loadGame == null)
            {
                string stored = Path.Combine(saveDir, "Parsek", "Saves", "parsek_rw_ids.sfs");
                File.Delete(stored);
                File.WriteAllBytes(stored + ".gz", new byte[] { 1, 2, 3, 4 });
            }

            Assert.False(RewindLauncher.InitiateRewind(rec, out _));

            Assert.Equal(rebuilt ? new[] { "clear", "refill" } : new string[0], IdTableSteps);
            Assert.Equal(1, ClaimedVesselHoldGhost.RewindSaveVesselCount);
            Assert.Equal(0, sceneLoads);
            Assert.False(RewindContext.IsRewinding);
        }

        public static bool GateOpen(ref bool __result, ref string reason) { __result = true; reason = null; return false; }
        public static bool StagedCopy(ref string tempAbsolutePath, ref string tempLoadName)
        {
            tempAbsolutePath = tempLoadName = "Parsek_Rewind_probe";
            return false;
        }
        public static bool SkipVoid() => false;

        private void WatchTheIdTables(string loadGame)
        {
            Prefix(typeof(GamePersistence).GetMethod("LoadGame",
                new[] { typeof(string), typeof(string), typeof(bool), typeof(bool) }), loadGame);
            foreach (string capture in new[] { "CaptureLive", "CaptureLiveVessels" })
                Prefix(typeof(PreRewindWorldCapture).GetMethod(capture, S), nameof(SkipVoid));
            VesselIdTables.ClearForTesting = () => IdTableSteps.Add("clear");
            VesselIdTables.RefillForTesting = why => IdTableSteps.Add("refill");
        }

        // Stock's LoadGame empties the id tables whatever it makes of the file, so a Re-Fly KSP
        // refuses to load, and one whose load throws, both leave the player in a scene without them.
        [Theory]
        [InlineData(nameof(NoParsedGame), "Rewind failed: KSP rejected the quicksave")]
        [InlineData(nameof(Throw), "Rewind failed: load error (injected)")]
        public void AReFlyWhoseLoadFails_RebuildsTheVesselIdTables(string loadGame, string message)
        {
            RecordingPaths.SaveRootOverrideForTesting = saveDir;
            WatchTheFailureExit();
            WatchTheIdTables(loadGame);
            Prefix(typeof(RewindInvoker).GetMethod("CanInvoke", S, null,
                new[] { typeof(RewindPoint), typeof(ChildSlot), typeof(string).MakeByRefType() }, null), nameof(GateOpen));
            Prefix(System.Linq.Enumerable.Single(typeof(RewindInvoker).GetMethods(S),
                m => m.Name == "CopyQuicksaveToSaveRoot" && m.GetParameters().Length == 5), nameof(StagedCopy));
            Prefix(typeof(RewindInvoker).GetMethod("HandleQuicksaveMissing", S), nameof(SkipVoid));
            Prefix(typeof(RewindInvoker).GetMethod("TryRestoreBundle", S), nameof(SkipVoid));
            var slot = new ChildSlot { SlotIndex = 0, OriginChildRecordingId = "probe" };
            ParsekScenario.SetInstanceForTesting(new ParsekScenario { RewindPoints = new List<RewindPoint>() });

            RewindInvoker.StartInvoke(new RewindPoint
                { RewindPointId = "rp_ids", UT = 42.0, ChildSlots = new List<ChildSlot> { slot } }, slot);

            Assert.Equal(message, Assert.Single(Messages));
            Assert.Equal(new[] { "clear", "refill" }, IdTableSteps);
            Assert.False(RewindInvokeContext.Pending);
        }

        [Theory]
        [InlineData(nameof(NoParsedGame))]
        [InlineData(nameof(Throw))]
        public void ADiscardReFlyWhoseLoadFails_RebuildsTheVesselIdTables(string loadGame)
        {
            WatchTheIdTables(loadGame);

            Assert.False((bool)typeof(RevertInterceptor).GetMethod("TryLoadGameAndAssign", S)
                .Invoke(null, new object[] { null, "Parsek_Rewind_probe", "rp_ids", "sess_ids" }));

            Assert.Equal(new[] { "clear", "refill" }, IdTableSteps);
        }

        // By the time the write finds the file held, a Re-Fly under way has ended: the message says so.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void SaveFileTakenDuringTheRewind_SaysWhenTheReFlyHasEnded(bool toCareerStart)
        {
            RecordingPaths.SaveRootOverrideForTesting = saveDir;
            PatchPersistentWrite(nameof(LockedForGood));
            Prefix(typeof(HighLogic).GetMethod("LoadScene", new[] { typeof(GameScenes) }), nameof(NoSceneLoad));
            Prefix(typeof(GamePersistence).GetMethod("LoadGame",
                new[] { typeof(string), typeof(string), typeof(bool), typeof(bool) }), nameof(ParsedGame));
            VesselIdTables.ClearForTesting = () => { };
            VesselIdTables.RefillForTesting = why => { };
            var scenario = new ParsekScenario
            {
                ActiveReFlySessionMarker = new ReFlySessionMarker
                    { SessionId = "live", TreeId = "t", ActiveReFlyRecordingId = "fork" },
            };
            ParsekScenario.SetInstanceForTesting(scenario);
            Recording rec = StoredLaunch("parsek_rw_refly");

            Assert.False(toCareerStart
                ? RewindLauncher.InitiateRewindToCareerStart("parsek_rw_refly")
                : RewindLauncher.InitiateRewind(rec, out _));

            Assert.Null(scenario.ActiveReFlySessionMarker);
            Assert.Equal(RewindLauncher.SaveFileInUseReFlyEndedMessage, Assert.Single(Messages));
        }

        // The hold can also begin after the check: the write then stops the rewind.
        [Fact]
        public void SaveFileTakenDuringTheRewind_StopsItAndPutsTheReplayScopeBack()
        {
            RecordingPaths.SaveRootOverrideForTesting = saveDir;
            PatchPersistentWrite(nameof(LockedForGood));
            Prefix(typeof(GamePersistence).GetMethod("LoadGame",
                new[] { typeof(string), typeof(string), typeof(bool), typeof(bool) }), nameof(ParsedGame));
            Prefix(typeof(HighLogic).GetMethod("LoadScene", new[] { typeof(GameScenes) }), nameof(NoSceneLoad));
            Recording rec = StoredLaunch("parsek_rw_late");
            string path = Path.Combine(saveDir, "Parsek", "Saves", "parsek_rw_late.sfs");
            File.WriteAllText(path, File.ReadAllText(path).Replace("\tFLIGHTSTATE",
                "\tSCENARIO\n\t{\n\t\tname = ParsekScenario\n\t\t" + PlaybackScopeTracker.NodeName
                + "\n\t\t{\n\t\t\t" + PlaybackScopeTracker.InScopeKey + " = replayed\n\t\t}\n\t}\n\tFLIGHTSTATE"));
            Game before = HighLogic.CurrentGame;

            Assert.False(RewindLauncher.InitiateRewind(rec, out bool refusalAnnounced));

            Assert.True(saveAttempts > 0, "the write was not reached: " + string.Join("\n", logLines));
            Assert.True(refusalAnnounced);
            Assert.Equal(RewindLauncher.SaveFileInUseMessage, Assert.Single(Messages));
            Assert.Equal(0, sceneLoads);
            Assert.Same(before, HighLogic.CurrentGame);
            Assert.False(RewindContext.IsRewinding);
            Assert.Contains(logLines, l => l.Contains("newInScope=1"));
            Assert.Equal(0, PlaybackScopeTracker.InReplayScopeCount);
        }

        [Fact]
        public void WaitUntilWritable_ChangesNothing_AndLeavesAMissingFileToTheWrite()
        {
            File.WriteAllText(PersistentPath, "GAME { }");
            Assert.True(FileIOUtils.WaitUntilWritable(PersistentPath, "Rewind"));
            Assert.Equal("GAME { }", File.ReadAllText(PersistentPath));
            Assert.True(FileIOUtils.WaitUntilWritable(Path.Combine(saveDir, "none.sfs"), "Rewind"));
            Assert.True(FileIOUtils.WaitUntilWritable(null, "Rewind"));
        }
    }
}
