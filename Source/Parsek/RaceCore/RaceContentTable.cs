using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Parsek
{
    /// <summary>How an install's copy of a part stands against the race content table.</summary>
    internal sealed class RacePartMatch
    {
        /// <summary>The installs whose version it is, or, with <see cref="Changes"/>, whose version is closest.</summary>
        internal string[] Sources;
        /// <summary><c>values</c>, <c>node</c>, <c>entry-cost</c>, <c>missing:&lt;module&gt;</c>, <c>changed:&lt;module&gt;</c>, <c>added:&lt;module&gt;</c> or <c>resource:&lt;name&gt;</c>; empty: a known version.</summary>
        internal readonly List<string> Changes = new List<string>();
        /// <summary>Variants with values the version does not have. A part flown in another variant is not changed.</summary>
        internal readonly List<string> ChangedVariants = new List<string>();
        /// <summary>Modules of a kind the version does not have at all: named, never a change (design 7.2, 7.15).</summary>
        internal readonly List<string> ExtraModules = new List<string>();
    }

    /// <summary>One known version of a part: the stock game's, ReStock's or ReStock+'s.</summary>
    internal sealed class RacePartVersion
    {
        internal string[] Sources;
        internal string Node;
        internal int EntryCost;
        internal string ValuesHash;
        /// <summary>As <see cref="GameplayValues.ValueGroup.Entry"/> writes them.</summary>
        internal string[] Modules;
        internal readonly Dictionary<string, string> Variants = new Dictionary<string, string>(StringComparer.Ordinal);
    }

    internal sealed class RaceContentPart
    {
        internal string Name;
        /// <summary><see cref="RaceContentTable.BaseSet"/>, <see cref="RaceContentTable.GameSet"/> or a token of <see cref="RacePartSets"/>.</summary>
        internal string Set;
        /// <summary>
        /// None in the table of a game whose creator does not have the part: what the game's mods make of it is not known,
        /// so whoever has it is not held to anything.
        /// </summary>
        internal readonly List<RacePartVersion> Versions = new List<RacePartVersion>();

        /// <summary>
        /// The version this install's part is. Every version counts, whatever sets the race counts and
        /// whatever else is installed (owner, 2026-12-22), and a version is taken whole: values of one
        /// with modules of another are changed values.
        /// <para>A module the version has and the part lacks is a change: the part no longer does what
        /// it does for everyone else. So is one more module of a kind the version has: a second gimbal
        /// turns the same engine further. A module of a kind it has not is only named. A module ReStock
        /// gives a part is in ReStock's version, so there it is no change.</para>
        /// </summary>
        /// <param name="node">Null: not compared (Sandbox has no tree).</param>
        /// <param name="entryCost">Null: not compared.</param>
        /// <param name="changedResources">
        /// Of <see cref="RaceContentTable.ChangedResources"/>. A resource that is another one here changes
        /// every part that holds or uses it, though the part itself reads as it should: a lighter fuel
        /// makes each tank lighter and each engine burn more of it.
        /// </param>
        internal RacePartMatch Match(GameplayValues seen, string node, int? entryCost, ICollection<string> changedResources)
        {
            RacePartMatch match = Versions.Select(v => MatchOne(v, seen, node, entryCost))
                .OrderBy(m => m.Changes.Count).ThenBy(m => m.ChangedVariants.Count).ThenBy(m => m.ExtraModules.Count).First();
            match.Changes.AddRange(seen.Resources.Where(changedResources.Contains).OrderBy(r => r, StringComparer.Ordinal)
                .Select(r => "resource:" + r));
            return match;
        }

        private static RacePartMatch MatchOne(RacePartVersion version, GameplayValues seen, string node, int? entryCost)
        {
            var match = new RacePartMatch { Sources = version.Sources };
            if (version.ValuesHash != seen.Hash)
                match.Changes.Add("values");
            if (node != null && node != version.Node)
                match.Changes.Add("node");
            if (entryCost.HasValue && entryCost != version.EntryCost)
                match.Changes.Add("entry-cost");

            List<string> left = seen.Modules.ConvertAll(m => m.Entry);
            // The equal ones first, so that of two modules of a kind the changed one is named.
            foreach (string module in version.Modules.Where(m => !left.Remove(m)).ToList())
            {
                string name = NameOf(module);
                int same = left.FindIndex(m => NameOf(m) == name);
                match.Changes.Add((same < 0 ? "missing:" : "changed:") + name);
                if (same >= 0)
                    left.RemoveAt(same);
            }
            foreach (string name in left.Select(NameOf))
            {
                if (version.Modules.Any(m => NameOf(m) == name))
                    match.Changes.Add("added:" + name);
                else
                    match.ExtraModules.Add(name);
            }

            foreach (GameplayValues.ValueGroup variant in seen.Variants)
            {
                string known;
                if (!version.Variants.TryGetValue(variant.Name, out known) || known != variant.Hash)
                    match.ChangedVariants.Add(variant.Name);
            }
            return match;
        }

        private static string NameOf(string entry)
        {
            int slash = entry.IndexOf('/');
            return slash < 0 ? entry : entry.Substring(0, slash);
        }
    }

    internal sealed class RaceTechNode
    {
        internal string Id;
        internal string Cost;
        internal bool AnyToUnlock;
        internal bool HideEmpty;
        internal string[] Parents;

        /// <summary>From an <c>RDNode</c> of the game's tree, as stock reads it (decompiled <c>RDTech.Load</c>, <c>ProtoRDNode.Load</c>).</summary>
        internal static RaceTechNode Read(ConfigNode rdNode)
        {
            return new RaceTechNode
            {
                Id = GameplayFingerprint.Clean(rdNode.GetValue("id")),
                Cost = GameplayFingerprint.Normalize(rdNode.GetValue("cost") ?? "0"),
                AnyToUnlock = GameplayFingerprint.Normalize(rdNode.GetValue("anyToUnlock") ?? "") == "True",
                HideEmpty = GameplayFingerprint.Normalize(rdNode.GetValue("hideEmpty") ?? "") == "True",
                Parents = rdNode.GetNodes("Parent").Select(p => GameplayFingerprint.Clean(p.GetValue("parentID")))
                    .OrderBy(p => p, StringComparer.Ordinal).ToArray(),
            };
        }

        /// <summary>The node as a line of the dump and the table.</summary>
        internal string AsLine => string.Join("|", Id, Cost, AnyToUnlock ? "True" : "False", HideEmpty ? "True" : "False",
            string.Join(",", Parents));
    }

    /// <summary>
    /// One race content table (design 7.2): the stock tech tree and every part that can count, with
    /// each version of it a player may have. <c>scripts/race/build_content_table.py</c> writes the file
    /// from dumps of real installs; a shipped one is never edited.
    /// <para>The file is flat <c>key = a|b|c</c> lines. A <c>part</c> line owns the <c>values</c> lines
    /// after it and a <c>values</c> line the <c>variant</c> lines after it.</para>
    /// <para>A game with gameplay mods brings a table of its own in the same form (<see cref="RaceGameTable"/>).
    /// Only there can a part be in the set <see cref="GameSet"/> and a <c>mod</c> line stand.</para>
    /// </summary>
    internal sealed class RaceContentTable
    {
        /// <summary>More than any planet pack has; a table can come from another player.</summary>
        internal const int MaxPlanets = 1000;

        internal const string BaseSet = "base";
        /// <summary>The parts of the gameplay mods of a game. They count in it like the base game's.</summary>
        internal const string GameSet = "game";

        internal string Id;
        /// <summary>The gameplay mods of the game; none in a table Parsek ships.</summary>
        internal readonly List<RaceGameMod> Mods = new List<RaceGameMod>();
        /// <summary>Each is held against all before it, and a rival's file can list as many as it has lines.</summary>
        internal const int MostMods = 1000;
        internal readonly Dictionary<string, RaceTechNode> Nodes = new Dictionary<string, RaceTechNode>(StringComparer.Ordinal);
        internal readonly Dictionary<string, RaceContentPart> Parts = new Dictionary<string, RaceContentPart>(StringComparer.Ordinal);
        /// <summary>Stock part upgrades, science experiments and the bodies' science multipliers: the dump's lines behind the name.</summary>
        internal readonly Dictionary<string, string> Upgrades = new Dictionary<string, string>(StringComparer.Ordinal);
        internal readonly Dictionary<string, string> Experiments = new Dictionary<string, string>(StringComparer.Ordinal);
        internal readonly Dictionary<string, string> Bodies = new Dictionary<string, string>(StringComparer.Ordinal);
        /// <summary>Each stock resource's <see cref="ResourceValues"/> by name.</summary>
        internal readonly Dictionary<string, string> Resources = new Dictionary<string, string>(StringComparer.Ordinal);
        /// <summary>Stock's physics settings and planets. Numbers, and compared as numbers (<see cref="RaceWorldValues.Near"/>).</summary>
        internal readonly RaceWorldReading World = new RaceWorldReading();

        private RaceLadder ladder;

        /// <summary>The rows of <paramref name="baseLadder"/> and, behind them, those of the planets that are not KSP's own.</summary>
        internal RaceLadder LadderOver(RaceLadder baseLadder)
        {
            if (ladder == null || ladder.Base != baseLadder)
                ladder = baseLadder.With(LadderWorlds.Rows(this));
            return ladder;
        }

        /// <summary>
        /// The part of this name when it counts in a race with these part sets, else null. The base game's always
        /// count, and those of the game's own mods. Where all parts count one that the table does not have is null too: it
        /// has no values to be held to (<see cref="UncountedParts"/>).
        /// </summary>
        internal RaceContentPart CountedPart(string name, ICollection<string> partSets)
        {
            RaceContentPart part;
            // A mod can name a part as no line can hold it.
            return (Parts.TryGetValue(name, out part) || (Mods.Count > 0 && Parts.TryGetValue(GameplayFingerprint.Clean(name), out part)))
                && (part.Set == BaseSet || part.Set == GameSet || RacePartSets.CountsAll(partSets) || partSets.Contains(part.Set)) ? part : null;
        }

        /// <summary>
        /// What a resource is, as a line of the dump and the table holds it behind the name: the loaded
        /// values of stock's <c>PartResourceDefinition</c> (density, unit cost, specific heat, and how it
        /// flows and is pumped when nothing else says so).
        /// </summary>
        internal static string ResourceValues(float density, float unitCost, float specificHeat, string flowMode, string transferMode)
        {
            return string.Join("|", new[] { density, unitCost, specificHeat }
                .Select(v => ((double)v).ToString("R", CultureInfo.InvariantCulture)).Concat(new[] { flowMode, transferMode }));
        }

        /// <summary>A <c>PARTUPGRADE</c> of the game as a line of the dump and the table holds it behind the name.</summary>
        internal static string UpgradeValues(ConfigNode upgrade)
        {
            return GameplayFingerprint.Clean(upgrade.GetValue("techRequired")) + "|"
                + GameplayFingerprint.Normalize(upgrade.GetValue("entryCost") ?? "0");
        }

        /// <summary>The same for an <c>EXPERIMENT_DEFINITION</c>.</summary>
        internal static string ExperimentValues(ConfigNode definition)
        {
            return GameplayFingerprint.Normalize(definition.GetValue("baseValue") ?? "0") + "|"
                + GameplayFingerprint.Normalize(definition.GetValue("scienceCap") ?? "0") + "|"
                + GameplayFingerprint.Normalize(definition.GetValue("dataScale") ?? "1");
        }

        /// <summary>The same for a body's science multipliers, landed first and recovery last.</summary>
        internal static string BodyValues(params float[] multipliers)
        {
            return string.Join("|", multipliers.Select(m => ((double)m).ToString("R", CultureInfo.InvariantCulture)));
        }

        /// <summary>
        /// The table's resources that are other ones in this install, or are not there. One only this
        /// install has is no difference: no part of the table uses it.
        /// </summary>
        internal HashSet<string> ChangedResources(IDictionary<string, string> here)
        {
            string values;
            return new HashSet<string>(Resources.Where(r => !here.TryGetValue(r.Key, out values) || values != r.Value)
                .Select(r => r.Key), StringComparer.Ordinal);
        }

        /// <summary>False with the reason of <see cref="RaceCfgText.TryParse"/> or the line that does not read.</summary>
        internal static bool TryParse(byte[] bytes, out RaceContentTable table, out string reason)
        {
            return TryParse(bytes, RaceCfgText.MaxLines, false, out table, out reason);
        }

        /// <param name="ofGame">The table a game brings, which can name mods and their parts.</param>
        internal static bool TryParse(byte[] bytes, int maxLines, bool ofGame, out RaceContentTable table, out string reason)
        {
            table = null;
            ConfigNode node;
            if (!RaceCfgText.TryParse(bytes, maxLines, out node, out reason))
                return false;
            var read = new RaceContentTable();
            RaceContentPart part = null;
            RacePartVersion version = null;
            foreach (ConfigNode.Value line in node.values)
            {
                if (!read.TryAdd(line.name, line.value.Split('|'), ofGame, ref part, ref version))
                {
                    reason = "bad:" + line.name + "=" + line.value;
                    return false;
                }
            }
            reason = string.IsNullOrEmpty(read.Id) || read.Nodes.Count == 0 || read.Parts.Count == 0 || read.Resources.Count == 0
                || (ofGame && read.Mods.Count == 0) || (!ofGame && read.Parts.Values.Any(p => p.Versions.Count == 0)) || read.World.Physics.Count != RaceWorldValues.PhysicsNames.Count
                || !new HashSet<string>(read.Bodies.Keys, StringComparer.Ordinal).SetEquals(read.World.Planets.Keys) || !read.PlacePlanets() ? "incomplete" : null;
            if (reason == null)
                table = read;
            return reason == null;
        }

        /// <summary>
        /// A planet of KSP's own needs no line: the shipped tables, and the games made before there were such lines, have it
        /// where KSP does. False when one that is not has none, or when a line is for no planet.
        /// </summary>
        private bool PlacePlanets()
        {
            foreach (string planet in World.Planets.Keys)
            {
                RacePlanetPlace stock;
                if (!World.Places.ContainsKey(planet) && RacePlanetPlace.Stock.TryGetValue(planet, out stock))
                    World.Places.Add(planet, stock);
            }
            return World.Places.Count == World.Planets.Count && World.Places.Keys.All(World.Planets.ContainsKey);
        }

        private bool TryAdd(string key, string[] cells, bool ofGame, ref RaceContentPart part, ref RacePartVersion version)
        {
            switch (key)
            {
                case "id":
                    Id = cells[0];
                    return true;
                case "mod":
                    if (!ofGame || cells.Length != 3 || cells[0].Length == 0 || Mods.Count == MostMods || RaceModCatalog.Find(Mods, cells[0]) != null)
                        return false;
                    Mods.Add(new RaceGameMod { FolderName = cells[0], Title = cells[1], Version = cells[2] });
                    return true;
                case "node":
                    if (cells.Length != 5 || Nodes.ContainsKey(cells[0]))
                        return false;
                    Nodes.Add(cells[0], new RaceTechNode
                    {
                        Id = cells[0], Cost = cells[1], AnyToUnlock = cells[2] == "True", HideEmpty = cells[3] == "True",
                        Parents = Names(cells[4]),
                    });
                    return true;
                case "upgrade":
                    return TryAddRest(Upgrades, cells);
                case "experiment":
                    return TryAddRest(Experiments, cells);
                case "body":
                    return TryAddRest(Bodies, cells);
                case "resource":
                    return TryAddRest(Resources, cells);
                case "physics":
                    int values;
                    return RaceWorldValues.PhysicsNames.TryGetValue(cells[0], out values) && TryAddWorld(World.Physics, cells, values);
                case "world":
                    return cells[0].Length > 0 && World.Planets.Count < MaxPlanets
                        && TryAddWorld(World.Planets, cells, RaceWorldValues.PlanetValues.Length);
                case "place":
                    RacePlanetPlace place;
                    if (!ofGame || World.Places.ContainsKey(cells[0]) || !RacePlanetPlace.TryRead(cells.Skip(1).ToArray(), out place))
                        return false;
                    World.Places.Add(cells[0], place);
                    return true;
                case "part":
                    if (cells.Length != 2 || Parts.ContainsKey(cells[0])
                        || (cells[1] != BaseSet && !(ofGame && cells[1] == GameSet) && Array.IndexOf(RacePartSets.All, cells[1]) < 0))
                        return false;
                    part = new RaceContentPart { Name = cells[0], Set = cells[1] };
                    version = null;
                    Parts.Add(part.Name, part);
                    return true;
                case "values":
                    int entryCost = 0;
                    if (part == null || cells.Length != 5
                        || !int.TryParse(cells[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out entryCost))
                        return false;
                    version = new RacePartVersion
                    {
                        Sources = Names(cells[0]), Node = cells[1], EntryCost = entryCost, ValuesHash = cells[3], Modules = Names(cells[4]),
                    };
                    part.Versions.Add(version);
                    return true;
                case "variant":
                    if (version == null || cells.Length != 2 || version.Variants.ContainsKey(cells[0]))
                        return false;
                    version.Variants.Add(cells[0], cells[1]);
                    return true;
                default:
                    return false;
            }
        }

        private static bool TryAddWorld(Dictionary<string, double[]> into, string[] cells, int count)
        {
            double[] values;
            if (into.ContainsKey(cells[0]) || !RaceWorldValues.TryReadLine(cells.Skip(1), count, out values))
                return false;
            into.Add(cells[0], values);
            return true;
        }

        private static bool TryAddRest(Dictionary<string, string> into, string[] cells)
        {
            if (cells.Length < 2 || into.ContainsKey(cells[0]))
                return false;
            into.Add(cells[0], string.Join("|", cells.Skip(1)));
            return true;
        }

        private static string[] Names(string cell)
        {
            return cell.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
        }
    }
}
