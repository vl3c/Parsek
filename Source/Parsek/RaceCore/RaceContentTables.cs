using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;

namespace Parsek
{
    /// <summary>
    /// The race content tables this build ships, each a file of <c>RaceCore/ContentTables/</c> embedded
    /// in the DLL under its id. A game names the table it was created with (<c>contentTableId</c>), so
    /// every table stays for good and new values are a new id. A build with no table at all creates
    /// games that name none, which are then compared with nothing.
    /// <para>Beside them it holds the tables of the games with gameplay mods that this process has met: each brings
    /// its own as a file (<see cref="RaceGameTable"/>), which has to be given to <see cref="AddGame"/> before
    /// anybody asks for it.</para>
    /// </summary>
    internal static class RaceContentTables
    {
        /// <summary>Followed by a number; the highest one is the newest.</summary>
        internal const string IdPrefix = "race-content-";
        private const string ResourcePrefix = "RaceContent.";
        private const string ResourceSuffix = ".cfg";
        private const string Tag = "Race";

        private static readonly ConcurrentDictionary<string, RaceContentTable> loaded =
            new ConcurrentDictionary<string, RaceContentTable>(StringComparer.Ordinal);

        private static string[] ids;

        /// <summary>Test seam: one more table this build knows, which no resource holds.</summary>
        internal static RaceContentTable ExtraForTesting;

        /// <summary>Oldest first.</summary>
        internal static string[] Ids => ids ?? (ids = SortIds(typeof(RaceContentTables).Assembly.GetManifestResourceNames()));

        /// <summary>The table a new game gets; null while this build ships none.</summary>
        internal static string CurrentId => Ids.LastOrDefault();

        internal static bool IsKnown(string id)
        {
            return Array.IndexOf(Ids, id) >= 0 || (id != null && loaded.ContainsKey(id)) || (ExtraForTesting != null && ExtraForTesting.Id == id);
        }

        /// <summary>False when <paramref name="id"/> is not <see cref="IsKnown"/>.</summary>
        internal static bool TryGet(string id, out RaceContentTable table)
        {
            table = ExtraForTesting != null && ExtraForTesting.Id == id ? ExtraForTesting : null;
            if (table != null || !IsKnown(id) || loaded.TryGetValue(id, out table))
                return table != null;
            string reason;
            if (!RaceContentTable.TryParse(ReadResource(id), out table, out reason) || table.Id != id)
                throw new InvalidDataException("race content table " + id + " does not read: " + (reason ?? "its id is " + table.Id));
            loaded[id] = table;
            ParsekLog.Info(Tag, string.Format(CultureInfo.InvariantCulture, "Content table: id={0} parts={1} nodes={2}",
                id, table.Parts.Count, table.Nodes.Count));
            return true;
        }

        /// <summary>
        /// Makes the table a game brought known, by the id it has. False with a reason when the bytes are not what
        /// the id stands for (<see cref="RaceGameTable.IdOf"/>), or not <paramref name="id"/>'s.
        /// </summary>
        internal static bool AddGame(string id, byte[] bytes, out string reason)
        {
            RaceContentTable table;
            reason = RaceGameTable.IdOf(bytes) != id ? RaceReadReasons.OtherBytes : null;
            if (reason != null || loaded.ContainsKey(id))
                return reason == null;
            if (!RaceContentTable.TryParse(bytes, RaceGameTable.MaxLines, true, out table, out reason))
                return false;
            if (table.Id != id)
            {
                reason = RaceReadReasons.OtherBytes;
                return false;
            }
            loaded[id] = table;
            ParsekLog.Info(Tag, string.Format(CultureInfo.InvariantCulture, "Content table: id={0} parts={1} nodes={2} mods={3} first={4}",
                id, table.Parts.Count, table.Nodes.Count, table.Mods.Count, table.Mods[0].FolderName));
            return true;
        }

        /// <summary>Forgets the tables of <see cref="AddGame"/>, as a restart of KSP does.</summary>
        internal static void ResetGamesForTesting()
        {
            foreach (string id in loaded.Keys.Where(RaceGameTable.IsGameId).ToList())
                loaded.TryRemove(id, out _);
        }

        internal static string[] SortIds(IEnumerable<string> resources)
        {
            return resources.Where(r => r.StartsWith(ResourcePrefix + IdPrefix, StringComparison.Ordinal))
                .Select(r => r.Substring(ResourcePrefix.Length, r.Length - ResourcePrefix.Length - ResourceSuffix.Length))
                .OrderBy(id => int.Parse(id.Substring(IdPrefix.Length), CultureInfo.InvariantCulture)).ToArray();
        }

        private static byte[] ReadResource(string id)
        {
            using (Stream stream = typeof(RaceContentTables).Assembly.GetManifestResourceStream(ResourcePrefix + id + ResourceSuffix))
            using (var bytes = new MemoryStream())
            {
                stream.CopyTo(bytes);
                return bytes.ToArray();
            }
        }
    }
}
