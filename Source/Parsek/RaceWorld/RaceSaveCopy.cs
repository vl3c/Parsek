using System;
using System.IO;

namespace Parsek
{
    /// <summary>
    /// Tells a multiplayer save that was copied under another name on this PC from one that was renamed (design 7.15,
    /// 8 case 3a). Both the save and its copy would write as one player, as two computers do.
    /// <c>local.cfg</c> goes with the copy and names the save it was last played in.
    /// </summary>
    internal static class RaceSaveCopy
    {
        /// <summary>
        /// Notes in <paramref name="memory"/> whose copy the save is, once in a visit of it. Returns the name that
        /// <c>local.cfg</c> has to get; null when it has the right one, and for a copy: it stays one until
        /// the player says that it is the save to go on with, or the other is gone. <paramref name="read"/> gives what a
        /// save directory holds.
        /// </summary>
        internal static string Check(IRaceFolder folder, RaceLink link, RaceLocal local, string saveFolder, SyncMemory memory, Func<string, RaceSaveRow> read)
        {
            if (local == null || string.IsNullOrEmpty(saveFolder) || memory.CopyOf != null || !RaceFreeze.WritesAllowed(out _)
                || string.Equals(local.SaveFolder, saveFolder, StringComparison.OrdinalIgnoreCase))
                return null;
            if (local.SaveFolder != null && !memory.CopyAsked)
            {
                memory.CopyAsked = true;
                if (HoldsSameGame(folder, link, local.SaveFolder, read))
                    memory.CopyOf = local.SaveFolder;
                ParsekLog.Info(RaceSyncDriver.Tag, memory.CopyOf != null ? "this save is a copy, nothing is shared from it: of=" + local.SaveFolder
                    : "this save has a new name: before=" + local.SaveFolder);
            }
            return memory.CopyOf == null ? saveFolder : null;
        }

        private static bool HoldsSameGame(IRaceFolder folder, RaceLink link, string save, Func<string, RaceSaveRow> read)
        {
            // The name comes out of a file. It has to be one folder beside this save.
            if (!RacePathRules.CheckRelative(save) || save.IndexOf('/') >= 0)
                return false;
            try
            {
                // <saves>/<save>/Parsek/Race/local.cfg
                string path = folder.PathOf(RaceManifestCodec.LocalFileName);
                for (int level = 0; level < 4 && !string.IsNullOrEmpty(path); level++)
                    path = Path.GetDirectoryName(path);
                if (string.IsNullOrEmpty(path) || !Directory.Exists(Path.Combine(path, save)))
                    return false;
                RaceSaveRow row = read(Path.Combine(path, save));
                return row != null && row.RaceId == link.RaceId && row.PlayerId == link.PlayerId;
            }
            catch (Exception ex)
            {
                // A save that cannot be read now may well be the same game, and to pause costs nothing.
                ParsekLog.Warn(RaceSyncDriver.Tag, "the save this one may be a copy of cannot be read: save=" + save + " " + ex.GetType().Name);
                return true;
            }
        }
    }
}
