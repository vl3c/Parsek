using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Parsek.Tests.Generators
{
    /// <summary>
    /// The one in-memory race folder: the save's local race directory and a race's shared folder,
    /// under the same path rules as the real adapters. <see cref="Reads"/> lists every read asked for.
    /// </summary>
    internal sealed class InMemoryRaceFolder : IRaceFolder, IRaceSharedFolder
    {
        internal const string RaceId = "race_0123456789abcdef0123456789abcdef";
        internal const string LocalPlayerId = "p_fedcba9876543210fedcba9876543210";

        internal readonly Dictionary<string, byte[]> Files = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        internal readonly List<string> Reads = new List<string>();

        /// <summary>A reason every read and listing answers with; null to serve the files.</summary>
        internal string FailWith;
        /// <summary>Another program holds this file: it is there and cannot be read.</summary>
        internal string HeldFile;

        internal InMemoryRaceFolder With(string path, string text)
        {
            Files[path] = Encoding.UTF8.GetBytes(text);
            return this;
        }

        internal InMemoryRaceFolder With(string path, ConfigNode node)
        {
            return With(path, CfgText(node));
        }

        internal InMemoryRaceFolder WithPlayer(ConfigNode player)
        {
            return With("players/" + player.GetValue("playerId") + "/player.cfg", player);
        }

        public bool TryRead(string relativePath, int maxBytes, out byte[] bytes, out string reason)
        {
            Reads.Add(relativePath);
            bytes = null;
            reason = FailWith
                ?? (!RacePathRules.CheckRelative(relativePath) ? RaceReadReasons.UnsafePath
                    : !Files.ContainsKey(relativePath) ? RaceReadReasons.NotFound
                    : relativePath == HeldFile ? "io:IOException"
                    : Files[relativePath].Length > maxBytes ? RaceReadReasons.TooLarge : null);
            if (reason != null)
                return false;
            bytes = (byte[])Files[relativePath].Clone();
            return true;
        }

        public bool TryList(string relativeDirectory, int maxEntries, out string[] names, out string reason)
        {
            string prefix = relativeDirectory + "/";
            names = Files.Keys.Where(p => p.StartsWith(prefix, StringComparison.Ordinal))
                .Select(p => p.Substring(prefix.Length).Split('/')[0])
                .Distinct().OrderBy(n => n, StringComparer.Ordinal).ToArray();
            reason = FailWith
                ?? (!RacePathRules.CheckRelative(relativeDirectory) ? RaceReadReasons.UnsafePath
                    : names.Length == 0 ? RaceReadReasons.NotFound
                    : names.Length > maxEntries ? RaceReadReasons.TooManyEntries : null);
            if (reason != null)
                names = null;
            return reason == null;
        }

        // ----- writes

        /// <summary>Every path a write was asked for, in order.</summary>
        internal readonly List<string> Writes = new List<string>();

        /// <summary>The write to this path is refused with <see cref="FailWriteWith"/>.</summary>
        internal string FailWriteTo;
        internal string FailWriteWith = "io:IOException";

        /// <summary>Every write after this many is refused: the disk is full, or the game ended there.</summary>
        internal int WritesLeft = int.MaxValue;

        /// <summary>What <see cref="CanWrite"/> answers; null: yes.</summary>
        internal string CannotWrite;

        /// <summary>What <see cref="UndoWrites"/> answers.</summary>
        internal bool UndoSucceeds = true;
        internal bool Undone;

        private readonly List<string> written = new List<string>();

        public bool SafeWriteNew(string relativePath, byte[] bytes, out string reason)
        {
            Writes.Add(relativePath);
            reason = !RacePathRules.CheckRelative(relativePath) ? RaceReadReasons.UnsafePath
                : relativePath == FailWriteTo || WritesLeft-- <= 0 ? FailWriteWith
                : Files.ContainsKey(relativePath) ? RaceReadReasons.AlreadyExists : null;
            if (reason != null)
                return false;
            Files[relativePath] = (byte[])bytes.Clone();
            written.Add(relativePath);
            return true;
        }

        public bool Replace(string relativePath, byte[] bytes, out string reason)
        {
            Writes.Add(relativePath);
            reason = !RacePathRules.CheckRelative(relativePath) ? RaceReadReasons.UnsafePath
                : relativePath == FailWriteTo || WritesLeft-- <= 0 ? FailWriteWith : null;
            if (reason == null)
                Files[relativePath] = (byte[])bytes.Clone();
            return reason == null;
        }

        /// <summary>The path itself: no file of this folder is on a disk.</summary>
        public string PathOf(string relativePath)
        {
            return RacePathRules.CheckRelative(relativePath) ? relativePath : null;
        }

        /// <summary>Every path a repair was asked for, each with the number of reads before it.</summary>
        internal readonly List<string> Repairs = new List<string>();

        public void RepairReplace(string relativePath)
        {
            Repairs.Add(relativePath + "@" + Reads.Count);
        }

        public bool Exists(string relativePath)
        {
            return RacePathRules.CheckRelative(relativePath) && Files.ContainsKey(relativePath);
        }

        public bool Move(string fromPath, string toPath, out string reason)
        {
            Writes.Add(toPath);
            reason = !RacePathRules.CheckRelative(fromPath) || !RacePathRules.CheckRelative(toPath) ? RaceReadReasons.UnsafePath
                : toPath == FailWriteTo ? FailWriteWith
                : Files.ContainsKey(toPath) ? RaceReadReasons.AlreadyExists
                : !Files.ContainsKey(fromPath) ? RaceReadReasons.NotFound : null;
            if (reason != null)
                return false;
            Files[toPath] = Files[fromPath];
            Files.Remove(fromPath);
            return true;
        }

        public bool Delete(string relativePath, out string reason)
        {
            reason = RacePathRules.CheckRelative(relativePath) ? null : RaceReadReasons.UnsafePath;
            if (reason == null)
                Files.Remove(relativePath);
            return reason == null;
        }

        public bool CanWrite(out string reason)
        {
            reason = CannotWrite;
            return reason == null;
        }

        public bool UndoWrites()
        {
            Undone = true;
            foreach (string path in written)
                Files.Remove(path);
            written.Clear();
            return UndoSucceeds;
        }

        /// <summary>The text <c>ConfigNode.Save</c> writes: the node's contents without its name.</summary>
        internal static string CfgText(ConfigNode node)
        {
            var text = new StringBuilder();
            AppendContents(node, "", text);
            return text.ToString();
        }

        private static void AppendContents(ConfigNode node, string indent, StringBuilder text)
        {
            foreach (ConfigNode.Value value in node.values)
                text.Append(indent).Append(value.name).Append(" = ").Append(value.value).Append("\r\n");
            foreach (ConfigNode child in node.nodes)
            {
                text.Append(indent).Append(child.name).Append("\r\n").Append(indent).Append("{\r\n");
                AppendContents(child, indent + "\t", text);
                text.Append(indent).Append("}\r\n");
            }
        }

        // ----- the three files, valid

        internal static ConfigNode RaceCfg(string raceId = RaceId)
        {
            var node = new ConfigNode();
            node.AddValue("raceFormat", "1");
            node.AddValue("raceId", raceId);
            node.AddValue("name", "Mun or Bust");
            node.AddValue("createdRealTime", "2026-12-22T18:30:05Z");
            node.AddValue("gameMode", "CAREER");
            node.AddValue("difficultyDigest", "d1g35t");
            node.AddValue("ladderId", RaceFormat.LadderStandard1);
            node.AddValue("dateUnit", RaceFormat.DateUnitSecond);
            node.AddValue("calendar", "KERBIN");
            node.AddValue("alternateSites", "True");
            node.AddValue("noRetakes", "False");
            node.AddValue("siteTableId", RaceFormat.SiteTableKerbinEquator1);
            node.AddNode("DIFFICULTY").AddValue("preset", "Normal");
            node.AddNode("PART_SETS");
            return node;
        }

        internal static ConfigNode PlayerCfg(string playerId = LocalPlayerId, string name = "Vera", int look = 1,
            int slot = 2, string joined = "2026-12-22T18:31:00Z", string raceId = null)
        {
            var node = new ConfigNode();
            node.AddValue("raceFormat", "1");
            if (raceId != null)
                node.AddValue("raceId", raceId);
            node.AddValue("playerId", playerId);
            node.AddValue("displayName", name);
            node.AddValue("look", look);
            node.AddValue("siteSlot", slot);
            node.AddValue("joinedRealTime", joined);
            return node;
        }

        internal static ConfigNode LocalCfg(string name = "Vera", int look = 1, string sharedFolder = "C:\\Sync\\Race")
        {
            var node = new ConfigNode();
            if (sharedFolder != null)
                node.AddValue("sharedFolderPath", sharedFolder);
            node.AddValue("displayName", name);
            node.AddValue("look", look);
            return node;
        }

        /// <summary>A player id whose 32 digits are all <paramref name="digit"/>.</summary>
        internal static string PlayerId(char digit)
        {
            return "p_" + new string(digit, 32);
        }
    }
}
