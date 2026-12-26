using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using HarmonyLib;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// A stock contract that asks for a new station, base or satellite notes the game's launch
    /// counter at the accept, and counts a ship as new when every part's launch number is at
    /// least that (stock <c>VesselUtilities.VesselLaunchedAfterID</c>). So the counter must not
    /// go back with Parsek's own time travel, and a ship the timeline brings back must keep the
    /// numbers it was launched with (todo DESIGN-REVIEW-2026-12-23, X2-G2).
    /// </summary>
    [Collection("Sequential")]
    public class LaunchNumberAfterRewindTests : IDisposable
    {
        private const BindingFlags S = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
        private readonly Harmony harmony = new Harmony("parsek.tests.launchnumber." + Guid.NewGuid().ToString("N"));
        private readonly List<string> logLines = new List<string>();
        private readonly HighLogic fetchBefore = HighLogic.fetch;
        private readonly string saveDir;
        private static uint savedCounter;
        private static uint? startedWithCounter;

        public LaunchNumberAfterRewindTests()
        {
            Reset();
            // HighLogic.CurrentGame reads and writes HighLogic.fetch, which is null headless.
            HighLogic.fetch = BackgroundRecorderCharacterizationSupport.Alive<HighLogic>();
            ParsekLog.TestSinkForTesting = l => logLines.Add(l);
            ParsekLog.ScreenMessageSinkForTesting = (msg, _) => { };
            VesselIdTables.ClearForTesting = () => { };
            VesselIdTables.RefillForTesting = why => { };
            saveDir = Path.Combine(Path.GetTempPath(), "parsek_launchno_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(saveDir, "Parsek", "Saves"));
            RecordingPaths.SaveRootOverrideForTesting = saveDir;
            ParsekScenario.SetInstanceForTesting(new ParsekScenario { RewindPoints = new List<RewindPoint>() });

            Prefix(typeof(GamePersistence).GetMethod("LoadGame",
                new[] { typeof(string), typeof(string), typeof(bool), typeof(bool) }), nameof(ParsedGame));
            foreach (string capture in new[] { "CaptureLive", "CaptureLiveVessels" })
                Prefix(typeof(PreRewindWorldCapture).GetMethod(capture, S), nameof(SkipVoid));
            Prefix(typeof(HighLogic).GetMethod("LoadScene", new[] { typeof(GameScenes) }), nameof(SkipVoid));
            Prefix(typeof(FlightDriver).GetMethod("StartAndFocusVessel", new[] { typeof(Game), typeof(int) }),
                nameof(NoteFlightStart));
            RewindLauncher.RewindWritePersistentForTesting = game => { startedWithCounter = game.launchID; return true; };
        }

        public void Dispose()
        {
            harmony.UnpatchAll(harmony.Id);
            Reset();
            HighLogic.fetch = fetchBefore;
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
            RewindContext.ResetForTesting();
            RewindInvokeContext.Clear();
            RewindLauncher.RewindWritePersistentForTesting = null;
            VesselIdTables.ResetForTesting();
            savedCounter = 0;
            startedWithCounter = null;
        }

        private void Prefix(MethodInfo target, string name)
        {
            Assert.NotNull(target);
            harmony.Patch(target, prefix: new HarmonyMethod(typeof(LaunchNumberAfterRewindTests).GetMethod(name, S)));
        }

        private static Game GameWithCounter(uint launchCounter)
        {
            var game = (Game)FormatterServices.GetUninitializedObject(typeof(Game));
            game.flightState = (FlightState)FormatterServices.GetUninitializedObject(typeof(FlightState));
            game.flightState.universalTime = 985.0;
            game.scenarios = new List<ProtoScenarioModule>();
            game.launchID = launchCounter;
            return game;
        }

        public static bool ParsedGame(ref Game __result) { __result = GameWithCounter(savedCounter); return false; }
        public static bool SkipVoid() => false;
        public static bool NoteFlightStart(Game stateToLoad) { startedWithCounter = stateToLoad.launchID; return false; }
        public static bool GateOpen(ref bool __result, ref string reason) { __result = true; reason = null; return false; }
        public static bool StagedCopy(ref string tempAbsolutePath, ref string tempLoadName)
        {
            tempAbsolutePath = tempLoadName = "Parsek_Rewind_probe";
            return false;
        }

        private void AssertStartedWith(uint saved, uint live, uint expected)
        {
            Assert.Equal(expected, startedWithCounter);
            Assert.Contains(logLines, l => l.Contains("[Rewind]")
                && l.Contains("launch counter save=" + saved + " before=" + live + " now=" + expected));
        }

        // ---------- the counter over each of Parsek's own time-travel loads

        [Theory]
        [InlineData(5u, 17u, 17u)]
        [InlineData(9u, 3u, 9u)]
        public void RewindToLaunch_StartsWithTheHigherLaunchCounter(uint saved, uint live, uint expected)
        {
            StoreRewindSave();
            savedCounter = saved;
            HighLogic.CurrentGame = GameWithCounter(live);

            Assert.True(RewindLauncher.InitiateRewind(
                new Recording { RecordingId = "own", VesselName = "Owner", RewindSaveFileName = "parsek_rw_no" }, out _));

            AssertStartedWith(saved, live, expected);
            Assert.Equal(expected, HighLogic.CurrentGame.launchID);
        }

        [Fact]
        public void WarpToGameStart_KeepsTheLaunchCounter()
        {
            StoreRewindSave();
            savedCounter = 1;
            HighLogic.CurrentGame = GameWithCounter(17);

            Assert.True(RewindLauncher.InitiateRewindToCareerStart("parsek_rw_no"));

            AssertStartedWith(1, 17, 17);
        }

        [Theory]
        [InlineData(5u, 17u, 17u)]
        [InlineData(9u, 3u, 9u)]
        public void ReFlyStart_StartsWithTheHigherLaunchCounter(uint saved, uint live, uint expected)
        {
            // EvaluateCanInvoke, not the short CanInvoke around it: Release inlines that one into callers an earlier test compiled.
            Prefix(typeof(RewindInvoker).GetMethod("EvaluateCanInvoke", S, null,
                new[] { typeof(RewindPoint), typeof(ChildSlot), typeof(string).MakeByRefType() }, null), nameof(GateOpen));
            Prefix(typeof(RewindInvoker).GetMethods(S).Single(
                m => m.Name == "CopyQuicksaveToSaveRoot" && m.GetParameters().Length == 5), nameof(StagedCopy));
            savedCounter = saved;
            HighLogic.CurrentGame = GameWithCounter(live);
            var slot = new ChildSlot { SlotIndex = 0, OriginChildRecordingId = "probe" };

            RewindInvoker.StartInvoke(new RewindPoint
                { RewindPointId = "rp_no", UT = 42.0, ChildSlots = new List<ChildSlot> { slot } }, slot);

            AssertStartedWith(saved, live, expected);
        }

        [Theory]
        [InlineData(5u, 17u, 17u)]
        [InlineData(9u, 3u, 9u)]
        public void DiscardReFly_LandsWithTheHigherLaunchCounter(uint saved, uint live, uint expected)
        {
            savedCounter = saved;
            HighLogic.CurrentGame = GameWithCounter(live);

            Type stagedType = typeof(RevertInterceptor).GetNestedType("StagedRewindPoint", BindingFlags.NonPublic);
            object staged = Activator.CreateInstance(stagedType, nonPublic: true);
            stagedType.GetField("LoadName", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(staged, "Parsek_Rewind_probe");
            Assert.True((bool)typeof(RevertInterceptor).GetMethod("TryLoadGameAndAssign", S)
                .Invoke(null, new object[] { staged, "rp_no", "sess_no" }));

            startedWithCounter = HighLogic.CurrentGame.launchID;
            AssertStartedWith(saved, live, expected);
        }

        private void StoreRewindSave()
        {
            File.WriteAllText(Path.Combine(saveDir, "Parsek", "Saves", "parsek_rw_no.sfs"),
                "GAME\n{\n\tversion = 1.12.5\n\tFLIGHTSTATE\n\t{\n\t\tversion = 1.12.5\n\t\tUT = 1000\n\t}\n}\n");
        }

        // ---------- the ship the timeline brings back

        // Launched as number 7 with a module of launch 9 docked to it.
        private static ConfigNode ReturnedStation()
        {
            var node = new ConfigNode("VESSEL");
            uint pid = 100;
            foreach (string number in new[] { "7", "7", "9" })
            {
                ConfigNode part = node.AddNode("PART");
                part.AddValue("persistentId", (pid++).ToString());
                part.AddValue("uid", (pid++).ToString());
                part.AddValue("mid", "3");
                part.AddValue("launchID", number);
            }
            uint fresh = 5000;
            VesselSnapshotOps.RegeneratePartIdentities(node, () => fresh++, () => fresh++, missionId: 42);
            return node;
        }

        // Stock's own test of an unloaded ship.
        private static bool StockCountsAsNew(ConfigNode vesselNode, uint contractNumber)
        {
            var proto = (ProtoVessel)FormatterServices.GetUninitializedObject(typeof(ProtoVessel));
            proto.protoPartSnapshots = new List<ProtoPartSnapshot>();
            foreach (ConfigNode partNode in vesselNode.GetNodes("PART"))
            {
                var part = (ProtoPartSnapshot)FormatterServices.GetUninitializedObject(typeof(ProtoPartSnapshot));
                part.partName = "probe";
                part.launchID = uint.Parse(partNode.GetValue("launchID"));
                proto.protoPartSnapshots.Add(part);
            }
            var vessel = (Vessel)FormatterServices.GetUninitializedObject(typeof(Vessel));
            typeof(UnityEngine.Object).GetField("m_CachedPtr", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(vessel, new IntPtr(1));
            vessel.protoVessel = proto;
            return FinePrint.Utilities.VesselUtilities.VesselLaunchedAfterID(contractNumber, vessel, "PotatoRoid");
        }

        [Theory]
        [InlineData(7u, true)]   // the contract the ship was launched for
        [InlineData(8u, false)]  // taken after its launch: part of it is older
        [InlineData(17u, false)] // taken after a rewind, while the ship was still a ghost
        public void ReturnedShip_IsNewOnlyForAContractTakenBeforeItsLaunch(uint contractNumber, bool expected)
        {
            Assert.Equal(expected, StockCountsAsNew(ReturnedStation(), contractNumber));
        }

        [Fact]
        public void ReturnedShip_KeepsEachPartsOwnLaunchNumber()
        {
            ConfigNode station = ReturnedStation();
            Assert.Equal(new[] { "7", "7", "9" }, station.GetNodes("PART").Select(p => p.GetValue("launchID")));
            Assert.Equal("7..9", VesselSnapshotOps.DescribeLaunchNumbers(station));
            Assert.Equal("none", VesselSnapshotOps.DescribeLaunchNumbers(new ConfigNode("VESSEL")));
        }

        // A returning ship is no launch: it takes no number from the game either.
        [Fact]
        public void NoParsekCode_TakesALaunchNumberFromTheGame()
        {
            string source = Path.GetFullPath(Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "Parsek"));
            var takers = Directory.GetFiles(source, "*.cs", SearchOption.AllDirectories)
                .Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar)
                    && SourceTextCache.ReadAllText(f).Contains("launchID++"))
                .Select(Path.GetFileName);
            Assert.Empty(takers);
        }
    }
}
