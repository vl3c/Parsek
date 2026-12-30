using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Parsek
{
    /// <summary>
    /// The content table of one game with gameplay mods (multiplayer plan R1-28), made from the shipped one and
    /// what the creator's KSP has, in the shipped one's form (<see cref="RaceContentTable"/>). It travels as a file
    /// beside the race file, and its id is a hash of what stands in it: a changed file is not the game's.
    /// </summary>
    internal static class RaceGameTable
    {
        internal const string FileName = "content.cfg";
        internal const string IdPrefix = "game-";
        private const int HashLength = 16;
        /// <summary>What the <c>values</c> line of the creator's own version of a part names as its source.</summary>
        internal const string CreatorSource = "creator";

        // Some 400 bytes and six lines a part, so room for a KSP with tens of thousands of them.
        internal const int MaxBytes = 16 * 1024 * 1024;
        internal const int MaxLines = 200000;

        private const string LineEnd = "\r\n";
        private const char Between = '|';

        /// <summary>The id of a game's own table; false for a shipped one's and for none.</summary>
        internal static bool IsGameId(string tableId)
        {
            return tableId != null && tableId.StartsWith(IdPrefix, StringComparison.Ordinal);
        }

        /// <summary>The id the bytes stand for: by all behind their first line, which names it.</summary>
        internal static string IdOf(byte[] bytes)
        {
            int start = Array.IndexOf(bytes, (byte)'\n') + 1;
            return IdPrefix + RaceHash.Proof256(bytes.Skip(start).ToArray()).Substring(0, HashLength);
        }

        /// <summary>
        /// The bytes of the game's table, which <see cref="IdOf"/> names.
        /// <para>The tree is the creator's, and so are the upgrades, the experiments, the science of the planets and
        /// the resources; what only the shipped table has of these stays, for a player with an expansion the creator
        /// lacks. Physics and Kerbin stay the shipped table's. Every other planet is as it is here, KSP's own too: Outer
        /// Planets Mod makes Eeloo a moon of its Sarnus, and what the creator does not have, the game does not have (R7-17). A
        /// creator whose Kerbin is another one, or who has a cheat on that changes gravity, makes no game (<see cref="KerbinFingerprint"/>).</para>
        /// <para>Every part of a mod of the game is in the set that always counts. A part of the shipped table keeps its
        /// versions there while the creator's is one of them; else his is the only one. One the creator does not have stands
        /// there without any: the game's mods may change it, and nobody can say how.</para>
        /// </summary>
        /// <param name="world">Of the creator's KSP, for the planets.</param>
        internal static byte[] Build(RaceContentTable shipped, RaceContentSeen seen, RaceWorldReading world, ICollection<RaceGameMod> gameMods)
        {
            var body = new StringBuilder();
            foreach (RaceGameMod mod in gameMods)
                Add(body, "mod", mod.FolderName, Cell(mod.Title), Cell(mod.Version));
            foreach (IGrouping<string, RaceTechNode> node in seen.Nodes.GroupBy(n => n.Id))
                Add(body, "node", node.First().AsLine);
            AddAll(body, "upgrade", shipped.Upgrades, seen.Upgrades);
            AddAll(body, "experiment", shipped.Experiments, seen.Experiments);
            AddAll(body, "resource", shipped.Resources, seen.Resources);
            foreach (KeyValuePair<string, double[]> value in shipped.World.Physics)
                Add(body, "physics", value.Key, RaceWorldValues.LineOf(value.Value));

            foreach (KeyValuePair<string, double[]> planet in world.Planets)
            {
                RacePlanetPlace place;
                string science;
                // One that no line can hold leaves the game without it, and its creator is told so (RaceContentCheck).
                if (!world.Places.TryGetValue(planet.Key, out place) || !seen.Bodies.TryGetValue(planet.Key, out science)
                    || !planet.Value.All(IsNumber) || !place.IsWhole)
                    continue;
                bool isHome = planet.Key == RacePlanetPlace.Home;
                Add(body, "world", planet.Key, RaceWorldValues.LineOf(isHome ? shipped.World.Planets[planet.Key] : planet.Value));
                Add(body, "body", planet.Key, science);
                Add(body, "place", planet.Key, (isHome ? RacePlanetPlace.Stock[planet.Key] : place).AsLine());
            }
            AddParts(body, shipped, seen, gameMods);

            byte[] rest = Encoding.UTF8.GetBytes(body.ToString());
            byte[] first = Encoding.UTF8.GetBytes("id = " + IdPrefix + RaceHash.Proof256(rest).Substring(0, HashLength) + LineEnd);
            return first.Concat(rest).ToArray();
        }

        private static bool IsNumber(double value) => !double.IsNaN(value) && !double.IsInfinity(value);

        private static void AddParts(StringBuilder body, RaceContentTable shipped, RaceContentSeen seen, ICollection<RaceGameMod> gameMods)
        {
            var none = new HashSet<string>();
            var here = new Dictionary<string, RaceSeenPart>(StringComparer.Ordinal);
            foreach (RaceSeenPart part in seen.Parts)
            {
                string name = GameplayFingerprint.Clean(part.Name);
                RaceContentPart known;
                shipped.Parts.TryGetValue(name, out known);
                bool ofMod = RaceModCatalog.Find(gameMods, part.FolderName) != null
                    // A patch that copies a stock part leaves the copy in stock's file.
                    || (known == null && RaceModCatalog.KindOf(part.FolderName) == RaceModKind.Stock);
                if (!ofMod && known == null)
                    continue;
                RacePartMatch match = ofMod ? null : known.Match(part.Values, GameplayFingerprint.Clean(part.Node), part.EntryCost, none);
                if ((match == null || match.Changes.Count + match.ChangedVariants.Count > 0) && !here.ContainsKey(name))
                {
                    here.Add(name, part);
                    Add(body, "part", name, ofMod ? RaceContentTable.GameSet : known.Set);
                    AddVersion(body, CreatorSource, part.Node, part.EntryCost, part.Values.Hash,
                        part.Values.Modules.Where(m => IsAskedOfAll(m.Name, seen, gameMods)).Select(m => m.Entry),
                        part.Values.Variants.Select(v => new KeyValuePair<string, string>(v.Name, v.Hash)));
                }
            }
            var installed = new HashSet<string>(seen.Parts.Select(p => GameplayFingerprint.Clean(p.Name)), StringComparer.Ordinal);
            foreach (RaceContentPart part in shipped.Parts.Values.Where(p => !here.ContainsKey(p.Name)))
            {
                Add(body, "part", part.Name, part.Set);
                // A part of the base game is held to KSP's own values also where the creator's install lacks it.
                if (part.Set != RaceContentTable.BaseSet && !installed.Contains(part.Name))
                    continue;
                foreach (RacePartVersion version in part.Versions)
                    AddVersion(body, string.Join(",", version.Sources), version.Node, version.EntryCost, version.ValuesHash, version.Modules, version.Variants);
            }
        }

        /// <summary>
        /// Whether everybody's copy of a part must have this module: stock's, a mod's of the game or a library's. One that
        /// a visual mod or a tool put there is this install's own affair, and would read as missing for all others.
        /// </summary>
        private static bool IsAskedOfAll(string module, RaceContentSeen seen, ICollection<RaceGameMod> gameMods)
        {
            string folder;
            if (!seen.ModuleFolders.TryGetValue(module, out folder))
                return false;
            RaceModKind kind = RaceModCatalog.KindOf(folder);
            return kind == RaceModKind.Stock || kind == RaceModKind.Library || RaceModCatalog.Find(gameMods, folder) != null;
        }

        private static void AddVersion(StringBuilder body, string sources, string node, int entryCost, string hash,
            IEnumerable<string> modules, IEnumerable<KeyValuePair<string, string>> variants)
        {
            Add(body, "values", sources, GameplayFingerprint.Clean(node), entryCost.ToString(CultureInfo.InvariantCulture), hash,
                string.Join(",", modules));
            foreach (KeyValuePair<string, string> variant in variants.GroupBy(v => v.Key).Select(v => v.First()))
                Add(body, "variant", variant.Key, variant.Value);
        }

        private static void AddAll(StringBuilder body, string key, Dictionary<string, string> shipped, Dictionary<string, string> here)
        {
            foreach (KeyValuePair<string, string> line in here.Concat(shipped.Where(l => !here.ContainsKey(l.Key))))
                Add(body, key, line.Key, line.Value);
        }

        private static string Cell(string text) => GameplayFingerprint.Clean(text);

        private static void Add(StringBuilder body, string key, params string[] cells)
        {
            body.Append(key).Append(" = ").Append(string.Join(Between.ToString(), cells)).Append(LineEnd);
        }
    }
}
