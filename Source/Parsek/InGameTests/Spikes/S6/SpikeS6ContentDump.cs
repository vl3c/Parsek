using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;

namespace Parsek.InGameTests.Spikes.S6
{
    // R0 spike branch only. Step (f): the raw input of the race content table. One file per run
    // at the main menu (folders, tech tree, parts, upgrades, experiments, bodies), and the tree
    // the R&D building shows. spikes/r0/S6/content_diff.py compares the files.
    internal static class SpikeS6ContentDump
    {
        internal static List<string> RnDLines;

        internal static List<string> MainMenuTech(out int trees)
        {
            // The read RDTechTree.LoadTechTree makes from the database (decompiled GetTechNodesFromDB).
            ConfigNode[] db = GameDatabase.Instance.GetConfigNodes("TechTree");
            trees = db.Length;
            var lines = new List<string>();
            foreach (ConfigNode tree in db)
                foreach (ConfigNode rd in tree.GetNodes("RDNode"))
                    lines.Add(SpikeS6Content.TechLine(rd.GetValue("id"), rd.GetValue("cost"),
                        string.Equals(rd.GetValue("anyToUnlock"), "True", StringComparison.OrdinalIgnoreCase),
                        rd.GetNodes("Parent").Select(p => p.GetValue("parentID"))));
            lines.Sort(StringComparer.Ordinal);
            return lines;
        }

        internal static List<string> RnDTech()
        {
            var lines = new List<string>();
            ProtoRDNode[] nodes = AssetBase.RnDTechTree?.GetTreeNodes();
            if (nodes != null)
                foreach (ProtoRDNode n in nodes)
                    if (n != null && n.tech != null)
                        lines.Add(SpikeS6Content.TechLine(n.tech.techID, SpikeCheck.N(n.tech.scienceCost, "R"), n.AnyParentToUnlock,
                            n.parents == null ? null : n.parents.Where(p => p != null && p.tech != null).Select(p => p.tech.techID)));
            lines.Sort(StringComparer.Ordinal);
            return lines;
        }

        internal static string WriteMainMenu(string label, out string summary)
        {
            var root = new ConfigNode("root");
            root.AddValue("label", label);
            string gameData = Path.Combine(KSPUtil.ApplicationRootPath, "GameData");
            ConfigNode folders = root.AddNode("GAMEDATA");
            foreach (string d in Directory.GetDirectories(gameData).Select(Path.GetFileName).OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
                folders.AddValue("folder", d);

            int trees;
            List<string> tech = MainMenuTech(out trees);
            ConfigNode db = root.AddNode("TECHTREE_DB");
            db.AddValue("trees", trees);
            foreach (string l in tech) db.AddValue("line", l);
            ConfigNode file = root.AddNode("TECHTREE_FILE");
            file.AddValue("defaultTechTreeUrl", new GameParameters().Career.TechTreeUrl);
            foreach (string l in SpikeS6Content.TechLinesFromCfg(SpikeS6Cfg.Parse(File.ReadAllText(
                         Path.Combine(gameData, "Squad", "Resources", "TechTree.cfg")))))
                file.AddValue("line", l);

            int parts = 0, bare = 0;
            ConfigNode all = root.AddNode("PARTS");
            foreach (AvailablePart ap in PartLoader.LoadedPartsList)
            {
                if (ap == null) continue;
                parts++;
                ConfigNode n = all.AddNode("PART");
                n.AddValue("name", ap.name);
                n.AddValue("partUrl", ap.partUrl ?? "");
                n.AddValue("TechRequired", ap.TechRequired ?? "");
                n.AddValue("entryCost", ap.entryCost);
                n.AddValue("cost", ap.cost);
                if (ap.partConfig != null) ap.partConfig.CopyTo(n.AddNode("CONFIG"));
                else bare++;
            }
            int upgrades = CopyAll(root.AddNode("PARTUPGRADES"), "PARTUPGRADE");
            int experiments = CopyAll(root.AddNode("EXPERIMENTS"), "EXPERIMENT_DEFINITION");
            ConfigNode bodies = root.AddNode("BODIES");
            foreach (CelestialBody b in FlightGlobals.Bodies)
            {
                ConfigNode n = bodies.AddNode("BODY");
                n.AddValue("name", b.bodyName);
                ConfigNode sv = n.AddNode("scienceValues");
                foreach (FieldInfo f in b.scienceValues.GetType().GetFields(BindingFlags.Instance | BindingFlags.Public))
                    sv.AddValue(f.Name, SpikeCsv.FormatField(f.GetValue(b.scienceValues)));
            }
            string path = Path.Combine(SpikeS6.Folder(), "content-" + label + "-mainmenu.cfg");
            root.Save(path);
            summary = SpikeCheck.F("trees={0} nodes={1} parts={2} partsWithoutConfig={3} partUpgrades={4} experiments={5}",
                trees, tech.Count, parts, bare, upgrades, experiments);
            return path;
        }

        internal static void WriteRnD(string label)
        {
            var root = new ConfigNode("root");
            root.AddValue("label", label);
            ConfigNode t = root.AddNode("TECHTREE_RND");
            foreach (string l in RnDLines) t.AddValue("line", l);
            root.Save(Path.Combine(SpikeS6.Folder(), "content-" + label + "-rnd.cfg"));
        }

        private static int CopyAll(ConfigNode into, string name)
        {
            ConfigNode[] nodes = GameDatabase.Instance.GetConfigNodes(name);
            foreach (ConfigNode c in nodes) c.CopyTo(into.AddNode(name));
            return nodes.Length;
        }
    }
}
