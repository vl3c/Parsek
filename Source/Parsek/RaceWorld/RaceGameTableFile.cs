using System;

namespace Parsek
{
    /// <summary>
    /// Makes the content table of a save's game known (<see cref="RaceContentTables.AddGame"/>) before anybody asks
    /// for it: from the save's own copy, and from the shared folder when that is gone or changed. The copy is then
    /// put right again.
    /// </summary>
    internal static class RaceGameTableFile
    {
        private const string Tag = "Race";

        /// <summary>Null when the table is known, or is not a game's own; else why it is not.</summary>
        /// <param name="folder">The race folder of the save.</param>
        /// <param name="openShared">Opens the shared folder its <c>local.cfg</c> names; asked only when it is needed.</param>
        internal static string MakeKnown(string tableId, IRaceFolder folder, Func<string, IRaceSharedFolder> openShared)
        {
            if (!RaceGameTable.IsGameId(tableId) || RaceContentTables.IsKnown(tableId))
                return null;
            byte[] bytes;
            string own, shared = null;
            folder.RepairReplace(RaceGameTable.FileName);
            if (folder.TryRead(RaceGameTable.FileName, RaceGameTable.MaxBytes, out bytes, out own) && RaceContentTables.AddGame(tableId, bytes, out own))
                return null;

            ConfigNode node;
            RaceLocal local;
            folder.RepairReplace(RaceManifestCodec.LocalFileName);
            if (!folder.TryRead(RaceManifestCodec.LocalFileName, RaceCfgText.MaxBytes, out bytes, out shared)
                || !RaceCfgText.TryParse(bytes, out node, out shared)
                || !RaceManifestCodec.TryReadLocal(node, out local, out shared))
                shared = RaceManifestCodec.LocalFileName + ":" + shared;
            else if (!RacePathRules.CheckRoot(local.SharedFolderPath))
                shared = RaceReadReasons.UnsafePath;
            else if (openShared(local.SharedFolderPath).TryRead(RaceGameTable.FileName, RaceGameTable.MaxBytes, out bytes, out shared)
                && RaceContentTables.AddGame(tableId, bytes, out shared))
            {
                string why;
                bool isBack = folder.Replace(RaceGameTable.FileName, bytes, out why);
                ParsekLog.Info(Tag, "Content table: taken from the shared folder, own=" + own + " putBack=" + (isBack ? "true" : why));
                return null;
            }
            ParsekLog.Warn(Tag, "Content table: id=" + tableId + " not found, own=" + own + " shared=" + shared);
            return own;
        }
    }
}
