using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;

namespace Parsek.Patches
{
    /// <summary>
    /// Where the lock of a multiplayer save (<see cref="RaceSaveLock"/>, plan R7-11) meets stock. Decompiled KSP
    /// 1.12.5: every save file is written by one of two <c>GamePersistence.SaveGame</c> methods, and every load a
    /// player can start reads it in <c>LoadSFSFile</c> and makes the game of it in <c>LoadGameCfg</c>. All of it
    /// goes by the file and not by <see cref="RaceGate"/>: the main menu writes and reads a save before the gate
    /// has looked at it, and one whose mark this build cannot read, or in which Parsek is off, must open too.
    /// A write that does not come through here leaves a save without the lock, and the next one gives it back.
    /// </summary>
    internal static class RaceSaveLockIo
    {
        internal const string Tag = "Race";

        /// <summary>
        /// The switch of the lock: false writes no locked file any more. Files that are locked still open.
        /// </summary>
        internal static bool Writes = true;

        /// <summary>False only while an in-game cell shows what a KSP without Parsek makes of the file.</summary>
        internal static bool ReadsForTesting = true;

        // Their class names, as the startup sweep keeps them (RaceSaveLockTests holds the two together).
        private const string FileReaderPatch = "RaceSaveUnlockFilePatch";
        private const string GameReaderPatch = "RaceSaveUnlockGamePatch";

        // The save stock is writing right now: the game, its file, and whether the file got the lock.
        private static Game saving;
        private static string savingFile;
        private static bool savingLocked;

        /// <summary>Files last read with the lock on; stock writes a new list file for one it had to read whole.</summary>
        private static readonly HashSet<string> readLocked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        internal struct Outer
        {
            internal Game Game;
            internal string File;
            internal bool Locked;
        }

        internal static string FileKey(string folder, string name) => folder + "/" + name;

        internal static Outer BeginSave(Game game, string name, string folder)
        {
            var outer = new Outer { Game = saving, File = savingFile, Locked = savingLocked };
            saving = game;
            savingFile = FileKey(folder, name);
            savingLocked = false;
            return outer;
        }

        internal static void EndSave(Outer outer)
        {
            saving = outer.Game;
            savingFile = outer.File;
            savingLocked = outer.Locked;
        }

        /// <summary>The game was written into <paramref name="root"/>, which stock saves to the file next.</summary>
        internal static void LockWritten(Game game, ConfigNode root)
        {
            // Stock writes a game into a node for other ends too: the revert states, a copy, a text.
            if (saving == null || !ReferenceEquals(game, saving))
                return;
            savingLocked = TryLock(root, savingFile);
        }

        /// <summary>Never throws: a save without the lock is a save, a save that was not written is lost.</summary>
        internal static bool TryLock(ConfigNode root, string file)
        {
            try
            {
                if (!Writes || !RaceSaveLock.Lock(root))
                    return false;
                if (!ReadersInPlace(ParsekHarmony.LastFailedPatchNames))
                {
                    RaceSaveLock.Unlock(root, out _);
                    ParsekLog.WarnRateLimited(Tag, "save-lock-no-readers",
                        "Save lock: not set, the patch that opens a locked save did not apply");
                    return false;
                }
                ParsekLog.Info(Tag, "Save lock: set file=" + file);
                return true;
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag, "Save lock: not set file=" + file + " " + ex.GetType().Name + ": " + ex.Message);
                return false;
            }
        }

        /// <summary>
        /// Pure: whether both patches that open a locked save applied. With one of them missing Parsek itself could
        /// not load what it locks, and the Space Center overwrites a save it cannot load.
        /// </summary>
        internal static bool ReadersInPlace(IReadOnlyList<string> failedPatches)
        {
            for (int i = 0; i < failedPatches.Count; i++)
            {
                if (failedPatches[i] == FileReaderPatch || failedPatches[i] == GameReaderPatch)
                    return false;
            }
            return true;
        }

        internal static bool Open(ConfigNode root, string file, string at)
        {
            if (!ReadsForTesting)
                return false;
            string real;
            if (!RaceSaveLock.Unlock(root, out real))
                return false;
            ParsekLog.Info(Tag, "Save lock: opened file=" + file + " at=" + at + " version=" + real);
            return true;
        }

        internal static void NoteRead(string file, bool locked)
        {
            if (locked)
                readLocked.Add(file);
            else
                readLocked.Remove(file);
        }

        /// <summary>Whether the file stock writes a list file (<c>.loadmeta</c>) for has the lock.</summary>
        internal static bool IsLocked(string file) => saving != null ? savingLocked : readLocked.Contains(file);
    }

    /// <summary>Scopes one write of a save, so that only the node that becomes the file gets the lock.</summary>
    [HarmonyPatch(typeof(GamePersistence), nameof(GamePersistence.SaveGame),
        new[] { typeof(Game), typeof(string), typeof(string), typeof(SaveMode) })]
    internal static class RaceSaveLockScopePatch
    {
        internal static void Prefix(Game game, string saveFileName, string saveFolder, out RaceSaveLockIo.Outer __state)
            => __state = RaceSaveLockIo.BeginSave(game, saveFileName, saveFolder);

        internal static void Finalizer(RaceSaveLockIo.Outer __state) => RaceSaveLockIo.EndSave(__state);
    }

    /// <summary>
    /// Sets the lock in the node before stock, or KSPCommunityFixes in its place, writes it out: that mod keeps the
    /// same node to load the next scene from.
    /// </summary>
    [HarmonyPatch(typeof(Game), nameof(Game.Save))]
    internal static class RaceSaveLockGamePatch
    {
        internal static void Postfix(Game __instance, ConfigNode rootNode) => RaceSaveLockIo.LockWritten(__instance, rootNode);
    }

    /// <summary>
    /// Stock writes the revert states (a launch, a revert to the editor) from the node it keeps them in, and reverts
    /// from the same node later, so that one is locked for the write alone.
    /// </summary>
    [HarmonyPatch(typeof(GamePersistence), nameof(GamePersistence.SaveGame),
        new[] { typeof(GameBackup), typeof(string), typeof(string), typeof(SaveMode) })]
    internal static class RaceSaveLockBackupPatch
    {
        internal static void Prefix(GameBackup game, string saveFileName, string saveFolder, out ConfigNode __state)
        {
            __state = RaceSaveLockIo.TryLock(game?.Config, RaceSaveLockIo.FileKey(saveFolder, saveFileName)) ? game.Config : null;
        }

        internal static void Finalizer(ConfigNode __state)
        {
            if (__state != null)
                RaceSaveLock.Unlock(__state, out _);
        }
    }

    /// <summary>Opens a locked file before stock's save upgrade, which reads the version first, is handed it.</summary>
    [HarmonyPatch(typeof(GamePersistence), nameof(GamePersistence.LoadSFSFile))]
    internal static class RaceSaveUnlockFilePatch
    {
        internal static void Postfix(string filename, string saveFolder, ConfigNode __result)
        {
            string file = RaceSaveLockIo.FileKey(saveFolder, filename);
            RaceSaveLockIo.NoteRead(file, RaceSaveLockIo.Open(__result, file, "file"));
        }
    }

    /// <summary>
    /// The last place before stock checks the version. KSPCommunityFixes (SceneLoadSpeedBoost) hands the node of the
    /// last save straight to it at a scene change and reads no file.
    /// </summary>
    [HarmonyPatch(typeof(GamePersistence), nameof(GamePersistence.LoadGameCfg))]
    internal static class RaceSaveUnlockGamePatch
    {
        [HarmonyPriority(Priority.First)]
        internal static void Prefix(ConfigNode node, string saveName) => RaceSaveLockIo.Open(node, saveName, "game");
    }

    /// <summary>
    /// The list file beside a save says the same version as the save: the Load windows go by it alone, so a KSP
    /// without Parsek lists the save as incompatible.
    /// </summary>
    [HarmonyPatch]
    internal static class RaceSaveListWritePatch
    {
        static MethodBase TargetMethod() => RaceSaveListReadPatch.Method("SaveToMetaFile");

        internal static void Prefix(string filename, string saveFolder, ref string ___kspVersion, out string __state)
        {
            __state = null;
            if (!RaceSaveLockIo.IsLocked(RaceSaveLockIo.FileKey(saveFolder, filename)))
                return;
            __state = ___kspVersion;
            ___kspVersion = RaceSaveLock.LockedVersion;
        }

        internal static void Finalizer(ref string ___kspVersion, string __state)
        {
            if (__state != null)
                ___kspVersion = __state;
        }
    }

    /// <summary>With Parsek the Load windows list a locked save as any other.</summary>
    [HarmonyPatch]
    internal static class RaceSaveListReadPatch
    {
        static MethodBase TargetMethod() => Method("Load");

        // PlayerProfileInfo is internal to stock.
        internal static MethodBase Method(string name)
            => AccessTools.Method(AccessTools.Inner(typeof(LoadGameDialog), "PlayerProfileInfo"), name);

        internal static void Postfix(ref string ___kspVersion, ref bool ___gameCompatible, ref long ___lastWriteTime)
        {
            if (!RaceSaveLockIo.ReadsForTesting)
                return;
            if (___kspVersion == RaceSaveLock.ListedWithoutParsek)
            {
                // No save has this time, so stock reads the save itself and writes the list file anew.
                ___lastWriteTime = 0;
                return;
            }
            if (___kspVersion != RaceSaveLock.LockedVersion)
                return;
            ___kspVersion = RaceSaveLock.LastKspVersion;
            ___gameCompatible = true;
        }
    }
}
