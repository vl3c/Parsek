using System;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// The lock of a multiplayer save (plan R7-11): the save file names a KSP version that no KSP opens, and
    /// Parsek puts the real one back before stock reads it. Without Parsek, KSP lists the save as made by an
    /// incompatible version and does not load it. What stock does with the version, read in the decompiled
    /// 1.12.5: docs/dev/research/race-save-lock-2026-12-27.md.
    /// </summary>
    internal static class RaceSaveLock
    {
        /// <summary>
        /// Below 0.21.0, so <c>Game(ConfigNode)</c> refuses it, and with a fourth part that is no number, so
        /// stock's save upgrade fails on it. A plain 0.0.0 would be enough for the first only: with a mod's
        /// upgrade script beside stock's the upgrade can raise such a version to 0.21.0, run every old script
        /// over a save of today and write that back.
        /// </summary>
        internal const string LockedVersion = "0.0.0.Parsek";

        /// <summary>
        /// What a KSP without Parsek writes into the list file (<c>.loadmeta</c>) of a locked save when it makes a new
        /// one: the three numbers it read, over a date and counts it did not.
        /// </summary>
        internal const string ListedWithoutParsek = "0.0.0";

        /// <summary>The value beside it that keeps the real version while the file is locked.</summary>
        internal const string RealVersionKey = "parsekRealVersion";

        /// <summary>The last KSP there is, for a locked file that lost every trace of its own version.</summary>
        internal const string LastKspVersion = "1.12.5";

        private const string GameNode = "GAME";
        private const string VersionKey = "version";
        private const string VersionFullKey = "versionFull";

        /// <summary>
        /// Locks a parsed save file with a race mark, readable or not. False, with nothing changed, for any other
        /// file and for one whose version is no version of KSP: that one could not be put back.
        /// </summary>
        internal static bool Lock(ConfigNode root)
        {
            ConfigNode game = root?.GetNode(GameNode);
            if (ScenarioNodeLookup.FindInGameNode(game, RaceFormat.ScenarioModuleName) == null)
                return false;
            string real = game.GetValue(VersionKey);
            if (ThreeNumbers(real) != real || real == null)
                return false;
            game.SetValue(RealVersionKey, real, true);
            game.SetValue(VersionKey, LockedVersion);
            return true;
        }

        /// <summary>
        /// Puts the real version back into a parsed save file; false when it was not locked. A file whose kept
        /// version is gone takes the one in <c>versionFull</c>, else <see cref="LastKspVersion"/>: the
        /// locked version is never a real one, so the save is never refused for it.
        /// </summary>
        internal static bool Unlock(ConfigNode root, out string real)
        {
            real = null;
            ConfigNode game = root?.GetNode(GameNode);
            if (game == null)
                return false;
            string version = game.GetValue(VersionKey);
            string kept = game.GetValue(RealVersionKey);
            // The player can have put the version back by hand and left the kept one.
            if (kept != null)
                game.RemoveValue(RealVersionKey);
            if (version != LockedVersion)
                return false;
            real = ThreeNumbers(kept) ?? ThreeNumbers(game.GetValue(VersionFullKey)) ?? LastKspVersion;
            game.SetValue(VersionKey, real);
            return true;
        }

        /// <summary>The first three numbers of a version such as <c>1.12.5.3190 (WindowsPlayer x64)</c>; null without them.</summary>
        internal static string ThreeNumbers(string version)
        {
            string[] parts = (version ?? "").Split('.');
            if (parts.Length < 3)
                return null;
            var numbers = new int[3];
            for (int i = 0; i < numbers.Length; i++)
            {
                if (!int.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out numbers[i]))
                    return null;
            }
            return string.Join(".", Array.ConvertAll(numbers, n => n.ToString(CultureInfo.InvariantCulture)));
        }
    }
}
