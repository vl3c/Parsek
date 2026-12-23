using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Parsek.InGameTests
{
    /// <summary>
    /// The text of a race content dump (multiplayer R1-19): what one install's tech tree and parts are,
    /// as the input of <c>scripts/race/build_content_table.py</c>. Dumps are committed to a public
    /// repository, so they hold names, listed numbers and hashes, never a part's config or a text of
    /// the game. Flat <c>key = value</c> lines; the lines under a <c>part</c> are that part's.
    /// </summary>
    internal sealed class RaceContentDump
    {
        /// <summary>Known to the script, which refuses another number.</summary>
        internal const int Format = 2;

        internal readonly List<string> Lines = new List<string> { "dumpFormat = " + Format };

        /// <summary><c>node</c>: the game's tree; <c>stockNode</c>: stock's own file as it is on disk.</summary>
        internal void AddTree(string key, IEnumerable<ConfigNode> rdNodes)
        {
            foreach (string line in rdNodes.Select(n => RaceTechNode.Read(n).Line).OrderBy(l => l, StringComparer.Ordinal))
                Add(key, line);
        }

        internal void Add(string key, params string[] cells)
        {
            Lines.Add(key + " = " + string.Join("|", cells));
        }

        internal void AddUpgrade(ConfigNode upgrade)
        {
            Add("upgrade", GameplayFingerprint.Clean(upgrade.GetValue("name")), GameplayFingerprint.Clean(upgrade.GetValue("techRequired")),
                GameplayFingerprint.Normalize(upgrade.GetValue("entryCost") ?? "0"));
        }

        internal void AddExperiment(ConfigNode definition)
        {
            Add("experiment", GameplayFingerprint.Clean(definition.GetValue("id")),
                GameplayFingerprint.Normalize(definition.GetValue("baseValue") ?? "0"),
                GameplayFingerprint.Normalize(definition.GetValue("scienceCap") ?? "0"),
                GameplayFingerprint.Normalize(definition.GetValue("dataScale") ?? "1"));
        }

        internal void AddBody(string name, params float[] multipliers)
        {
            Add("body", new[] { GameplayFingerprint.Clean(name) }
                .Concat(multipliers.Select(m => ((double)m).ToString("R", CultureInfo.InvariantCulture))).ToArray());
        }

        internal void AddResource(string name, string values)
        {
            Add("resource", name, values);
        }

        internal void AddPart(string name, string url, string node, int entryCost, GameplayValues values)
        {
            Add("part", GameplayFingerprint.Clean(name), url.Replace('|', '_'), GameplayFingerprint.Clean(node),
                entryCost.ToString(CultureInfo.InvariantCulture), values.Hash);
            foreach (string line in values.Part)
                Add("value", line);
            foreach (GameplayValues.ValueGroup module in values.Modules.OrderBy(m => m.Entry, StringComparer.Ordinal))
            {
                Add("module", module.Entry);
                foreach (string line in module.Lines)
                    Add("moduleValue", line);
            }
            foreach (GameplayValues.ValueGroup variant in values.Variants)
            {
                Add("variant", variant.Name, variant.Hash);
                foreach (string line in variant.Lines)
                    Add("variantValue", line);
            }
        }

        /// <summary>
        /// The part's values with only stock's modules. A mod's own module is no part of a table: the
        /// tools of the install a dump is made on would otherwise be asked of every player.
        /// </summary>
        internal static GameplayValues ReadStock(ConfigNode partConfig, float cost, Func<string, bool> isStockModule)
        {
            GameplayValues values = GameplayFingerprint.Read(partConfig, cost);
            values.Modules.RemoveAll(m => !isStockModule(m.Name));
            return values;
        }

        /// <summary>What of this dump's tree, upgrades, experiments, bodies and resources is not in the table, or not there.</summary>
        internal List<string> CompareTree(RaceContentTable table)
        {
            IEnumerable<string> known = table.Nodes.Values.Select(n => "node = " + n.Line)
                .Concat(table.Upgrades.Select(u => "upgrade = " + u.Key + "|" + u.Value))
                .Concat(table.Experiments.Select(e => "experiment = " + e.Key + "|" + e.Value))
                .Concat(table.Bodies.Select(b => "body = " + b.Key + "|" + b.Value))
                .Concat(table.Resources.Select(r => "resource = " + r.Key + "|" + r.Value));
            var here = new HashSet<string>(Lines.Where(l => l.StartsWith("node = ", StringComparison.Ordinal)
                || l.StartsWith("upgrade = ", StringComparison.Ordinal) || l.StartsWith("experiment = ", StringComparison.Ordinal)
                || l.StartsWith("body = ", StringComparison.Ordinal) || l.StartsWith("resource = ", StringComparison.Ordinal)));
            here.SymmetricExceptWith(known);
            return here.OrderBy(l => l, StringComparer.Ordinal).ToList();
        }
    }
}
