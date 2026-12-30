using System;
using System.Collections.Generic;
using System.Linq;

namespace Parsek
{
    /// <summary>One part this install has.</summary>
    internal sealed class RaceSeenPart
    {
        internal string Name;
        internal string Title;
        internal string Node;
        internal int EntryCost;
        internal GameplayValues Values;
        /// <summary>The mod it comes from (<see cref="RaceModCatalog.FolderOf"/>).</summary>
        internal string FolderName;
    }

    /// <summary>What a race content table is compared with: this install's tech tree, resources and parts.</summary>
    internal sealed class RaceContentSeen
    {
        /// <summary>A list and not a map: two trees in the game's files are one tree to stock, with a node twice.</summary>
        internal readonly List<RaceTechNode> Nodes = new List<RaceTechNode>();
        internal readonly List<RaceSeenPart> Parts = new List<RaceSeenPart>();
        /// <summary>As the table's maps of these names hold them.</summary>
        internal readonly Dictionary<string, string> Upgrades = new Dictionary<string, string>(StringComparer.Ordinal);
        internal readonly Dictionary<string, string> Experiments = new Dictionary<string, string>(StringComparer.Ordinal);
        internal readonly Dictionary<string, string> Bodies = new Dictionary<string, string>(StringComparer.Ordinal);
        internal Dictionary<string, string> Resources = new Dictionary<string, string>(StringComparer.Ordinal);
        /// <summary>What a player calls a node, an upgrade, an experiment or a resource, by <see cref="TitleKey"/>.</summary>
        internal readonly Dictionary<string, string> Titles = new Dictionary<string, string>(StringComparer.Ordinal);

        /// <summary>The mod that brings each kind of part module, by the module's name; stock's own are <c>Squad</c>'s.</summary>
        internal readonly Dictionary<string, string> ModuleFolders = new Dictionary<string, string>(StringComparer.Ordinal);

        internal static string TitleKey(string kind, string id) => kind + "/" + id;

        /// <summary>The id where the install has no title for it.</summary>
        internal string TitleOf(string kind, string id)
        {
            string title;
            return Titles.TryGetValue(TitleKey(kind, id), out title) && !string.IsNullOrEmpty(title) ? title : id;
        }
    }

    internal enum RaceContentDifferenceKind
    {
        NodeMissing,
        NodeCost,
        /// <summary>The nodes it needs first, whether one of them is enough, or whether it hides while empty.</summary>
        NodeRules,
        Upgrade,
        Experiment,
        BodyScience,
        Resource,
        PartNode,
        PartEntryCost,
        PartValues,
        PartVariant,
        /// <summary>KSP's physics settings, one difference however many of them are changed.</summary>
        Physics,
        /// <summary>A planet, one difference however much of it is changed.</summary>
        Planet,
        PlanetMissing,
        /// <summary>A planet here that the game does not have.</summary>
        PlanetNotInGame,
        /// <summary>The physics settings and the planets could not be read.</summary>
        WorldUnreadable,
        /// <summary>The tree and the parts could not be read.</summary>
        Unreadable,
        /// <summary>Gameplay mods of the game that are not here, one difference however many.</summary>
        ModsMissing,
        /// <summary>Gameplay mods here that are not the game's, one difference however many.</summary>
        ModsNotInGame,
        ModsUnreadable,
    }

    /// <summary>One thing that is not as the race content table has it.</summary>
    internal sealed class RaceContentDifference
    {
        internal readonly RaceContentDifferenceKind What;
        internal readonly string Id;
        internal readonly string Title;
        /// <summary>What it is in this install and in the table, where a line of text can say it.</summary>
        internal readonly string Here, There;
        /// <summary>How many more values of the same thing differ.</summary>
        internal readonly int More;

        internal RaceContentDifference(RaceContentDifferenceKind kind, string id, string title, string here = null, string there = null,
            int more = 0)
        {
            More = more;
            What = kind;
            Id = id;
            Title = title;
            Here = here;
            There = there;
        }

        /// <summary>For the log.</summary>
        public override string ToString() => What + ":" + Id;
    }

    /// <summary>How an install differs from a race's content table.</summary>
    internal sealed class RaceContentDiff
    {
        internal static readonly RaceContentDiff None = new RaceContentDiff();

        /// <summary>The mods, the physics settings and the planets first, which touch every flight, then the tree, the resources and the parts.</summary>
        internal readonly List<RaceContentDifference> Differences = new List<RaceContentDifference>();

        /// <summary>
        /// The tree, or what sets how fast science buys it, is another one: nothing this game records
        /// scores while it is (design 7.2).
        /// </summary>
        internal bool TreeDiffers;

        /// <summary>
        /// The physics settings, or a planet, are other ones: no flight made meanwhile scores either. Unlike
        /// the tree it leaves nothing behind in the save.
        /// </summary>
        internal bool PhysicsDiffers, PlanetsDiffer;

        /// <summary>The gameplay mods are not the game's: as with <see cref="PhysicsDiffers"/>, no flight made meanwhile scores.</summary>
        internal bool ModsDiffer;

        /// <summary>The <see cref="RaceSetupReasons"/> reason for them where the game is refused; null when they are the game's.</summary>
        internal string ModsReason;

        /// <summary>
        /// The counted parts with other values, in dot form, and behind a part's name the variants of it
        /// that have (<see cref="VariantKey"/>): a flight is judged by the variant it flew. Where all parts count also a part
        /// the table does not have: a copy that a patch made of a part, or one of another version of the game's mods.
        /// </summary>
        internal readonly HashSet<string> Changed = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>The table is a game's own (<see cref="RaceGameTable"/>), so a difference is not one from stock.</summary>
        internal bool OfGameTable;

        internal bool Any => Differences.Count > 0;

        /// <summary>No difference was found, but not everything could be read to look for one.</summary>
        internal bool OnlyUnread => Any && Differences.TrueForAll(d => d.What == RaceContentDifferenceKind.Unreadable
            || d.What == RaceContentDifferenceKind.WorldUnreadable || d.What == RaceContentDifferenceKind.ModsUnreadable);

        /// <summary>
        /// A planet is another one, one is missing or one is too many: the game is refused, also where others may play without
        /// scoring (owner, 2026-12-29). Planets that could not be read are not known to be others.
        /// </summary>
        internal bool HasOtherPlanets => Differences.Exists(IsPlanet);

        internal static bool IsPlanet(RaceContentDifference d) => d.What == RaceContentDifferenceKind.Planet
            || d.What == RaceContentDifferenceKind.PlanetMissing || d.What == RaceContentDifferenceKind.PlanetNotInGame;

        internal static string VariantKey(string part, string variant) => part + ":" + variant;
    }

    internal enum RaceContentVerdict
    {
        /// <summary>Nothing differs, or the race names no table.</summary>
        Pass,
        /// <summary>It differs, and the race allows play without scoring.</summary>
        Warn,
        /// <summary>It differs, and the race does not, or its planets differ.</summary>
        Refuse,
    }

    /// <summary>
    /// The gameplay mod, tech tree, part-value, physics and planet check of a race (design 7.2), asked at create, at join and before a
    /// race save's first scene.
    /// </summary>
    internal static class RaceContentCheck
    {
        internal const string TitleNode = "node", TitleUpgrade = "upgrade", TitleExperiment = "experiment", TitleResource = "resource";

        private const string Tag = "Race";
        private const string Sandbox = "SANDBOX", Career = "CAREER";

        /// <summary>
        /// What of <paramref name="seen"/> is not as the table has it; the physics settings and the planets
        /// join with <see cref="WithWorld"/>.
        ///
        /// <para>What this install has and the table does not is no difference: a mod's branch of the
        /// tree, its parts, upgrades, experiments and resources. Where such a branch takes a counted
        /// part, holds a counted upgrade or stands before a node of the table, that part, upgrade or
        /// node differs itself.</para>
        /// <para>Nor is a counted part, an upgrade or an experiment that is not installed: a player
        /// without an expansion lacks its parts and its experiments, and has less to score with.</para>
        /// </summary>
        /// <param name="bypassEntryCost">The race's entry purchase bypass: a part costs nothing to unlock.</param>
        internal static RaceContentDiff Compare(RaceContentTable table, RaceContentSeen seen, string gameMode,
            bool bypassEntryCost, ICollection<string> partSets)
        {
            var diff = new RaceContentDiff { OfGameTable = table.Mods.Count > 0 };
            bool tree = gameMode != Sandbox, entryCosts = gameMode == Career && !bypassEntryCost;
            if (tree)
            {
                CompareTree(table, seen, diff);
                CompareRest(diff, RaceContentDifferenceKind.Upgrade, table.Upgrades, seen.Upgrades,
                    id => seen.TitleOf(TitleUpgrade, id), values => entryCosts ? values : values.Split('|')[0]);
                CompareRest(diff, RaceContentDifferenceKind.Experiment, table.Experiments, seen.Experiments,
                    id => seen.TitleOf(TitleExperiment, id), values => values);
                CompareRest(diff, RaceContentDifferenceKind.BodyScience, table.Bodies, seen.Bodies, id => id, values => values);
                diff.TreeDiffers = diff.Any;
            }

            HashSet<string> changedResources = table.ChangedResources(seen.Resources);
            var parts = new List<RaceContentDifference>();
            var used = new HashSet<string>(StringComparer.Ordinal);
            foreach (RaceSeenPart part in seen.Parts)
            {
                RaceContentPart known = table.CountedPart(part.Name, partSets);
                if (known == null)
                {
                    // Nothing says what such a part should be, so only one that every player is free to have is not held
                    // against its flights. No line of the check: the game itself is not another one for it.
                    if (RacePartSets.CountsAll(partSets) && !RaceModCatalog.IsFreeToHave(part.FolderName))
                        diff.Changed.Add(part.Name);
                }
                else if (known.Versions.Count > 0)
                    ComparePart(part, known.Match(part.Values, tree ? part.Node : null, entryCosts ? part.EntryCost : (int?)null, changedResources),
                        known, seen, diff, parts, used);
            }
            // Each once, and not every tank and engine that holds it.
            diff.Differences.AddRange(used.OrderBy(r => r, StringComparer.Ordinal)
                .Select(r => new RaceContentDifference(RaceContentDifferenceKind.Resource, r, seen.TitleOf(TitleResource, r))));
            diff.Differences.AddRange(parts);
            return diff;
        }

        private static void CompareTree(RaceContentTable table, RaceContentSeen seen, RaceContentDiff diff)
        {
            foreach (RaceTechNode known in table.Nodes.Values)
            {
                List<RaceTechNode> here = seen.Nodes.FindAll(n => n.Id == known.Id);
                RaceTechNode other = here.Find(n => n.AsLine != known.AsLine);
                if (here.Count > 0 && other == null)
                    continue;
                diff.Differences.Add(new RaceContentDifference(
                    other == null ? RaceContentDifferenceKind.NodeMissing
                        : other.Cost != known.Cost ? RaceContentDifferenceKind.NodeCost : RaceContentDifferenceKind.NodeRules,
                    known.Id, seen.TitleOf(TitleNode, known.Id), other?.Cost, known.Cost));
            }
        }

        private static void CompareRest(RaceContentDiff diff, RaceContentDifferenceKind kind, Dictionary<string, string> table,
            Dictionary<string, string> seen, Func<string, string> titleOf, Func<string, string> compared)
        {
            foreach (KeyValuePair<string, string> known in table)
            {
                string here;
                if (seen.TryGetValue(known.Key, out here) && compared(here) != compared(known.Value))
                    diff.Differences.Add(new RaceContentDifference(kind, known.Key, titleOf(known.Key)));
            }
        }

        private static void ComparePart(RaceSeenPart part, RacePartMatch match, RaceContentPart known, RaceContentSeen seen,
            RaceContentDiff diff, List<RaceContentDifference> parts, HashSet<string> usedResources)
        {
            const string resource = "resource:";
            usedResources.UnionWith(match.Changes.Where(c => c.StartsWith(resource, StringComparison.Ordinal))
                .Select(c => c.Substring(resource.Length)));
            if (match.Changes.Count > 0)
                diff.Changed.Add(part.Name);
            diff.Changed.UnionWith(match.ChangedVariants.Select(v => RaceContentDiff.VariantKey(part.Name, v)));

            // One line for a part, whatever all is changed of it.
            RacePartVersion version = known.Versions.First(v => v.Sources == match.Sources);
            if (match.Changes.Contains("node"))
                parts.Add(new RaceContentDifference(RaceContentDifferenceKind.PartNode, part.Name, part.Title,
                    seen.TitleOf(TitleNode, part.Node), seen.TitleOf(TitleNode, version.Node)));
            else if (match.Changes.Any(c => c != "entry-cost" && !c.StartsWith(resource, StringComparison.Ordinal)))
                parts.Add(new RaceContentDifference(RaceContentDifferenceKind.PartValues, part.Name, part.Title));
            else if (match.Changes.Contains("entry-cost"))
                parts.Add(new RaceContentDifference(RaceContentDifferenceKind.PartEntryCost, part.Name, part.Title,
                    RaceSetupText.Number(part.EntryCost), RaceSetupText.Number(version.EntryCost)));
            else if (match.ChangedVariants.Count > 0)
                parts.Add(new RaceContentDifference(RaceContentDifferenceKind.PartVariant, part.Name, part.Title));
        }

        /// <summary>
        /// <paramref name="content"/>, which holds for the whole process, together with how the physics
        /// settings and the planets are now. In every mode: Sandbox flies under them too.
        /// </summary>
        /// <param name="here">Null: they could not be read.</param>
        internal static RaceContentDiff WithWorld(RaceContentDiff content, RaceContentTable table, RaceWorldReading here)
        {
            var physics = new List<RaceValueDifference>();
            var planets = new List<RaceValueDifference>();
            if (here != null)
                RaceWorldValues.Compare(table.World, here, physics, planets);
            List<string> notInGame = here == null ? new List<string>() : RaceWorldValues.PlanetsNotIn(table.World, here);
            if (here != null && physics.Count + planets.Count + notInGame.Count == 0)
                return content;
            var diff = new RaceContentDiff
            {
                TreeDiffers = content.TreeDiffers, PhysicsDiffers = here == null || physics.Count > 0,
                PlanetsDiffer = here == null || planets.Count + notInGame.Count > 0, OfGameTable = table.Mods.Count > 0,
            };
            if (here == null)
                diff.Differences.Add(new RaceContentDifference(RaceContentDifferenceKind.WorldUnreadable, "world", null));
            if (physics.Count > 0)
                diff.Differences.Add(DifferenceOf(RaceContentDifferenceKind.Physics, physics[0].Name,
                    physics[0].What.Length == 0 ? physics[0].Name : physics[0].Name + "(" + physics[0].What + ")", physics));
            foreach (IGrouping<string, RaceValueDifference> planet in planets.GroupBy(p => p.Name))
                diff.Differences.Add(planet.First().What == null
                    ? new RaceContentDifference(RaceContentDifferenceKind.PlanetMissing, planet.Key, planet.Key)
                    : DifferenceOf(RaceContentDifferenceKind.Planet, planet.Key, planet.Key + "'s " + planet.First().What, planet.ToList()));
            diff.Differences.AddRange(notInGame.ConvertAll(p => new RaceContentDifference(RaceContentDifferenceKind.PlanetNotInGame, p, p)));
            diff.Differences.AddRange(content.Differences);
            diff.Changed.UnionWith(content.Changed);
            return diff;
        }

        /// <summary><paramref name="content"/> together with which gameplay mods are the game's and which are here.</summary>
        /// <param name="here">Null: they could not be read.</param>
        internal static RaceContentDiff WithMods(RaceContentDiff content, ICollection<RaceGameMod> ofGame, ICollection<RaceInstalledMod> here)
        {
            var mods = new List<RaceContentDifference>();
            if (here == null)
                mods.Add(new RaceContentDifference(RaceContentDifferenceKind.ModsUnreadable, "mods", null));
            else
            {
                AddMods(mods, RaceContentDifferenceKind.ModsMissing, RaceModCheck.Missing(ofGame, here));
                AddMods(mods, RaceContentDifferenceKind.ModsNotInGame, RaceModCheck.Extra(ofGame, here));
            }
            if (mods.Count == 0)
                return content;
            var diff = new RaceContentDiff
            {
                TreeDiffers = content.TreeDiffers, PhysicsDiffers = content.PhysicsDiffers, PlanetsDiffer = content.PlanetsDiffer,
                OfGameTable = content.OfGameTable, ModsDiffer = true, ModsReason = here == null ? null : RaceModCheck.Check(ofGame, here),
            };
            diff.Differences.AddRange(mods);
            diff.Differences.AddRange(content.Differences);
            diff.Changed.UnionWith(content.Changed);
            return diff;
        }

        private static void AddMods(List<RaceContentDifference> mods, RaceContentDifferenceKind kind, List<string> names)
        {
            if (names.Count > 0)
                mods.Add(new RaceContentDifference(kind, RaceSetupText.Number(names.Count), RaceSetupText.Few(names)));
        }

        private static RaceContentDifference DifferenceOf(RaceContentDifferenceKind kind, string id, string title,
            List<RaceValueDifference> values)
        {
            return new RaceContentDifference(kind, id, title, values[0].HereText ?? RaceSetupText.Value(values[0].Here),
                values[0].ThereText ?? RaceSetupText.Value(values[0].There), values.Count - 1);
        }

        /// <summary>
        /// The answer for an install that could not be read: nothing it flies is known to be fair.
        /// </summary>
        internal static RaceContentDiff Unreadable(string detail)
        {
            var diff = new RaceContentDiff { TreeDiffers = true };
            diff.Differences.Add(new RaceContentDifference(RaceContentDifferenceKind.Unreadable, detail, null));
            return diff;
        }

        internal static RaceContentVerdict Decide(RaceContentDiff diff, bool allowUnscoredPlay)
        {
            return !diff.Any ? RaceContentVerdict.Pass
                : allowUnscoredPlay && !diff.HasOtherPlanets ? RaceContentVerdict.Warn : RaceContentVerdict.Refuse;
        }

        /// <summary>
        /// The whole answer for a race that is made, joined or loaded: null to go on, else the
        /// <see cref="RaceSetupReasons"/> reason, with the player's words for what differs behind the token.
        /// </summary>
        /// <param name="tableId">The race's table; null: it names none, and nothing differs.</param>
        /// <param name="confirmUnscored">
        /// Asked with the text of the warning when the race may be played without scoring; false stops.
        /// </param>
        /// <param name="hasSave">
        /// The player has a save of the race already: what only could not be read never keeps him out of it.
        /// </param>
        internal static string Ask(string tableId, RaceContentDiff diff, bool allowUnscoredPlay, Func<string, bool> confirmUnscored,
            bool hasSave = false)
        {
            RaceContentVerdict verdict = Decide(diff, allowUnscoredPlay || (hasSave && diff.OnlyUnread));
            ParsekLog.Info(Tag, "Content check: result=" + verdict.ToString().ToLowerInvariant()
                + " table=" + (tableId ?? "none") + " differences=" + RaceSetupText.Number(diff.Differences.Count)
                + " first=" + (diff.Any ? string.Join(",", diff.Differences.Take(RaceSetupText.DifferencesShown)) : "none")
                + " tree=" + (diff.TreeDiffers ? "differs" : "same") + " changedParts=" + RaceSetupText.Number(diff.Changed.Count)
                + " physics=" + (diff.PhysicsDiffers ? "differs" : "same") + " planets=" + (diff.PlanetsDiffer ? "differs" : "same")
                + " mods=" + (diff.ModsDiffer ? "differ" : "same"));
            if (verdict == RaceContentVerdict.Refuse)
                return (allowUnscoredPlay ? null : diff.ModsReason) ?? RaceSetupReasons.With(RaceSetupReasons.ContentDiffers,
                    diff.HasOtherPlanets ? RaceSetupText.DescribePlanets(diff) : RaceSetupText.Describe(diff));
            return verdict == RaceContentVerdict.Pass || confirmUnscored(RaceSetupText.UnscoredWarning(diff))
                ? null : RaceSetupReasons.ContentNotConfirmed;
        }

        /// <summary>The one line for an answered warning, whoever answered.</summary>
        internal static void LogChoice(bool goOn, string source)
        {
            ParsekLog.Info(Tag, "Content warning: choice=" + (goOn ? "continue" : "cancel") + " source=" + source);
        }
    }
}
