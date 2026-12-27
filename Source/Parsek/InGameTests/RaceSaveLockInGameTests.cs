using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Parsek.InGameTests.Helpers;
using Parsek.Patches;
using SaveUpgradePipeline;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// Live proof of the lock of a multiplayer save (multiplayer R7-11): stock's own code writes, lists and loads
    /// saves of the running game, with Parsek's readers and, in one cell, without them, which is all that a KSP
    /// without Parsek lacks. The xUnit suite proves the rules. Every cell works on save slots of its own. Hosted by
    /// RACE-42-saves-need-parsek; self-skips outside a race.
    /// </summary>
    public class RaceSaveLockInGameTests
    {
        private const string Tag = "RaceSaveLockInGame";
        private const string SlotPrefix = "parsek-save-lock-";

        private static string PathOf(string slot) => QuickloadResumeHelpers.GetSavePath(HighLogic.SaveFolder, slot);

        private static string ListPathOf(string slot) => Path.ChangeExtension(PathOf(slot), ".loadmeta");

        /// <summary>The file as it stands on the disk, read past every patch.</summary>
        private static ConfigNode OnDisk(string slot)
        {
            ConfigNode root = ConfigNode.Load(PathOf(slot));
            InGameAssert.IsTrue(root != null && root.HasNode("GAME"), "no save file " + slot);
            return root;
        }

        private static string VersionOf(ConfigNode root) => root.GetNode("GAME").GetValue("version");

        private static void Write(Game game, string slot, bool locked)
        {
            bool before = RaceSaveLockIo.Writes;
            try
            {
                RaceSaveLockIo.Writes = locked;
                InGameAssert.IsFalse(string.IsNullOrEmpty(
                    GamePersistence.SaveGame(game, slot, HighLogic.SaveFolder, SaveMode.OVERWRITE)), "stock did not write " + slot);
            }
            finally
            {
                RaceSaveLockIo.Writes = before;
            }
        }

        private static Game Load(string slot, bool nullIfIncompatible = true)
            => GamePersistence.LoadGame(slot, HighLogic.SaveFolder, nullIfIncompatible, true);

        /// <summary>What stock's Load windows show for the save (decompiled <c>LoadGameDialog.GetSaveData</c>).</summary>
        private static bool ListedAsCompatible(string slot, out string version)
        {
            Type info = AccessTools.Inner(typeof(LoadGameDialog), "PlayerProfileInfo");
            object save = Activator.CreateInstance(info, true);
            info.GetField("name").SetValue(save, slot);
            save = AccessTools.Method(typeof(LoadGameDialog), "GetSaveData")
                .Invoke(null, new[] { save, slot, HighLogic.SaveFolder });
            version = (string)info.GetField("kspVersion").GetValue(save);
            return (bool)info.GetField("gameCompatible").GetValue(save);
        }

        private static void AssertListed(string slot, bool compatible, string what)
        {
            string version;
            bool answer = ListedAsCompatible(slot, out version);
            InGameAssert.IsTrue(answer == compatible, what + ": the Load window lists it with version " + version
                + (answer ? " as one it can load" : " as incompatible"));
        }

        private static void DeleteSlots(params string[] slots)
        {
            RaceSaveLockIo.ReadsForTesting = true;
            foreach (string slot in slots)
                QuickloadResumeHelpers.TryDeleteSaveSlot(slot);
        }

        private static Game RunningGame() => HighLogic.CurrentGame.Updated();

        private static string RunningVersion()
            => Versioning.version_major + "." + Versioning.version_minor + "." + Versioning.Revision;

        [InGameTest(Category = "RaceSaveLock", Scene = GameScenes.SPACECENTER,
            Description = "A save that stock writes in a race carries the lock on the disk, in the save and in its "
                + "list file; stock's Load windows list it as any other, with the list file and without, and "
                + "LoadGame opens it with its real version.")]
        public void ARaceSave_IsLockedOnTheDisk_AndParsekOpensIt()
        {
            RaceTestContext.RequireRace();
            const string slot = SlotPrefix + "open";
            string running = RunningVersion();
            try
            {
                Write(RunningGame(), slot, true);
                ConfigNode disk = OnDisk(slot);
                InGameAssert.AreEqual(RaceSaveLock.LockedVersion, VersionOf(disk), "the version in the save file");
                InGameAssert.AreEqual(running, disk.GetNode("GAME").GetValue(RaceSaveLock.RealVersionKey), "the version kept in the save file");
                InGameAssert.IsTrue(File.ReadAllText(ListPathOf(slot)).Contains(RaceSaveLock.LockedVersion), "the list file is not locked");

                AssertListed(slot, true, "with its list file");
                File.Delete(ListPathOf(slot));
                AssertListed(slot, true, "without its list file");
                InGameAssert.IsTrue(File.ReadAllText(ListPathOf(slot)).Contains(RaceSaveLock.LockedVersion),
                    "the list file stock wrote anew is not locked");

                Game game = Load(slot);
                InGameAssert.IsTrue(game != null && game.compatible, "LoadGame refused the save");
                string read = game.file_version_major + "." + game.file_version_minor + "." + game.file_version_revision;
                InGameAssert.AreEqual(running, read, "the version LoadGame read");
                InGameAssert.IsNotNull(RaceTestContext.FindRaceProto(game), "the loaded game lost its mark");
                ParsekLog.Info(Tag, "ARaceSave_IsLockedOnTheDisk_AndParsekOpensIt: locked on disk, opened with version=" + read);
            }
            finally
            {
                DeleteSlots(slot);
            }
        }

        [InGameTest(Category = "RaceSaveLock", Scene = GameScenes.SPACECENTER,
            Description = "With Parsek's readers off, as in a KSP without it, stock lists a race save as incompatible, "
                + "does not load it, cannot run its save upgrade over it, and leaves the file as it was; the same "
                + "save with its version put back by hand opens.")]
        public void WithoutParseksReaders_StockRefusesIt_AndLeavesTheFile()
        {
            RaceTestContext.RequireRace();
            const string slot = SlotPrefix + "refused", byHand = SlotPrefix + "by-hand";
            try
            {
                Write(RunningGame(), slot, true);
                byte[] before = File.ReadAllBytes(PathOf(slot));
                RaceSaveLockIo.ReadsForTesting = false;

                AssertListed(slot, false, "with its list file");
                File.Delete(ListPathOf(slot));
                AssertListed(slot, false, "without its list file");
                InGameAssert.IsTrue(Load(slot) == null, "LoadGame opened the save");
                Exception upgrade = null;
                try
                {
                    NodeUtil.GetCfgVersion(GamePersistence.LoadSFSFile(slot, HighLogic.SaveFolder), LoadContext.SFS);
                }
                catch (Exception ex)
                {
                    upgrade = ex;
                }
                InGameAssert.IsNotNull(upgrade, "stock's save upgrade can read the locked version");
                InGameAssert.IsTrue(before.SequenceEqual(File.ReadAllBytes(PathOf(slot))), "stock changed the save it refused");

                // The user guide's way back, one line put back by hand.
                File.WriteAllText(PathOf(byHand), File.ReadAllText(PathOf(slot)).Replace(
                    "\tversion = " + RaceSaveLock.LockedVersion, "\tversion = " + RunningVersion()));
                AssertListed(byHand, true, "put back by hand");
                InGameAssert.IsNotNull(Load(byHand), "LoadGame refused the save put back by hand");

                RaceSaveLockIo.ReadsForTesting = true;
                // The list file is the one stock wrote without Parsek.
                AssertListed(slot, true, "with Parsek again");
                InGameAssert.IsNotNull(Load(slot), "LoadGame refused the save with Parsek again");
                ParsekLog.Info(Tag, "WithoutParseksReaders_StockRefusesIt_AndLeavesTheFile: refused with "
                    + upgrade.GetType().Name + ", by hand and with Parsek opened");
            }
            finally
            {
                DeleteSlots(slot, byHand);
            }
        }

        /// <summary>The lines two texts do not share, each with its side and place left out.</summary>
        private static List<string> Differing(string a, string b)
        {
            string[] x = a.Split('\n'), y = b.Split('\n');
            return x.Except(y).Select(l => "-" + l).Concat(y.Except(x).Select(l => "+" + l)).ToList();
        }

        [InGameTest(Category = "RaceSaveLock", Scene = GameScenes.SPACECENTER,
            Description = "The running game written with the lock and without: the two files differ in the lock alone, "
                + "and each of them loaded and saved again differs from what it was in the same lines.")]
        public void SaveLoadSave_ChangesNothingThatStockDoesNotChange()
        {
            RaceTestContext.RequireRace();
            const string plain = SlotPrefix + "plain", locked = SlotPrefix + "locked",
                plainAgain = SlotPrefix + "plain-again", lockedAgain = SlotPrefix + "locked-again";
            try
            {
                Game game = RunningGame();
                Write(game, plain, false);
                Write(game, locked, true);
                InGameAssert.AreEqual(RaceSaveLock.LockedVersion, VersionOf(OnDisk(locked)), "the locked file");
                string plainText = OnDisk(plain).ToString(), lockedText = Unlocked(locked);
                List<string> between = Differing(plainText, lockedText);
                InGameAssert.IsTrue(plainText == lockedText, "the lock changed " + between.Count + " other lines, first " + between.FirstOrDefault());

                Write(Load(plain), plainAgain, false);
                Write(Load(locked), lockedAgain, true);
                InGameAssert.AreEqual(RaceSaveLock.LockedVersion, VersionOf(OnDisk(lockedAgain)), "the locked file, saved again");
                string plainThen = OnDisk(plainAgain).ToString(), lockedThen = Unlocked(lockedAgain);
                List<string> then = Differing(plainThen, lockedThen);
                InGameAssert.IsTrue(plainThen == lockedThen, "saved again, the locked file differs in " + then.Count
                    + " lines from the plain one, first " + then.FirstOrDefault());
                ParsekLog.Info(Tag, "SaveLoadSave_ChangesNothingThatStockDoesNotChange: same files, stock itself changes lines="
                    + Differing(plainText, plainThen).Count);
            }
            finally
            {
                DeleteSlots(plain, locked, plainAgain, lockedAgain);
            }
        }

        private static string Unlocked(string slot)
        {
            ConfigNode root = OnDisk(slot);
            InGameAssert.IsTrue(RaceSaveLock.Unlock(root, out _), slot + " is not locked");
            return root.ToString();
        }

        private static void StockLoad(Type stock, object owner, string slot)
        {
            MethodBase load = AccessTools.Method(stock, "quickLoad", new[] { typeof(string), typeof(string) });
            InGameAssert.IsNotNull(load, stock.Name + ".quickLoad");
            load.Invoke(owner, new object[] { slot, HighLogic.SaveFolder });
        }

        [InGameTest(Category = "RaceSaveLock", Scene = GameScenes.SPACECENTER,
            Description = "The Space Center's Load window reads a locked save and takes it through stock's save "
                + "upgrade: what turns a Space Center save back is Parsek's own rule, not the version.")]
        public IEnumerator TheSpaceCentersLoadWindow_ReadsALockedSave()
        {
            RaceTestContext.RequireRace();
            const string slot = SlotPrefix + "window";
            KSCPauseMenu menu = null;
            Game before = HighLogic.CurrentGame;
            try
            {
                Write(RunningGame(), slot, true);
                menu = KSCPauseMenu.Create(() => { });
                StockLoad(typeof(KSCPauseMenu), menu, slot);
                yield return null;
                yield return null;
                InGameAssert.IsTrue(ReferenceEquals(before, HighLogic.CurrentGame), "the save that the rule turns back was loaded");
                InGameAssert.IsTrue(HighLogic.LoadedScene == GameScenes.SPACECENTER, "the scene after a refused load");
                ParsekLog.Info(Tag, "TheSpaceCentersLoadWindow_ReadsALockedSave: read");
            }
            finally
            {
                if (menu != null)
                    AccessTools.Method(typeof(KSCPauseMenu), "Dismiss").Invoke(menu, null);
                DeleteSlots(slot);
            }
        }

        [InGameTest(Category = "RaceSaveLock", Scene = GameScenes.FLIGHT, RunLast = true,
            Description = "Stock's own quicksave of a flight in a race is locked on the disk, and stock's own "
                + "quickload, the method behind F9 and the flight's Load window, takes the flight back to it: a new "
                + "flight scene, the same ship, the same game.")]
        public IEnumerator F9_OpensTheLockedQuicksaveOfThisFlight()
        {
            string raceId = RaceTestContext.RequireRace().Link.RaceId;
            const string slot = SlotPrefix + "f9";
            uint ship = FlightGlobals.ActiveVessel.persistentId;
            int flight = ParsekFlight.Instance != null ? ParsekFlight.Instance.GetInstanceID() : 0;
            try
            {
                MethodBase save = AccessTools.Method(typeof(QuickSaveLoad), "doSave");
                InGameAssert.IsNotNull(save, "QuickSaveLoad.doSave");
                save.Invoke(QuickSaveLoad.fetch, new object[] { slot, "#autoLOC_174669" });
                InGameAssert.AreEqual(RaceSaveLock.LockedVersion, VersionOf(OnDisk(slot)), "the version in the quicksave");
                yield return new WaitForSeconds(1f);

                StockLoad(typeof(QuickSaveLoad), QuickSaveLoad.fetch, slot);
                yield return QuickloadResumeHelpers.WaitForFlightReady(flight, 60f);
                InGameAssert.AreEqual(ship, FlightGlobals.ActiveVessel.persistentId, "the ship after F9");
                InGameAssert.AreEqual(raceId, RaceTestContext.RequireRace().Link.RaceId, "the game after F9");
                ParsekLog.Info(Tag, "F9_OpensTheLockedQuicksaveOfThisFlight: back in the flight");
            }
            finally
            {
                DeleteSlots(slot);
            }
        }
    }
}
