using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace Parsek.InGameTests
{
    /// <summary>
    /// The race content table's dev tool (multiplayer R1-19), as an in-game test because only a loaded
    /// game has the parts as ModuleManager left them. Hosted by RACE-22, which is flown by hand in the
    /// three installs a table is built from (r1-mode-and-setup.md, R1-19 "Making the table").
    /// </summary>
    public class RaceDevTests
    {
        private const string Tag = "RaceDevInGame";
        internal const string DumpFileName = "race-content-dump.cfg";

        [InGameTest(Category = "RaceDev", Scene = GameScenes.MAINMENU,
            Description = "Writes race-content-dump.cfg (the tech tree, the resources, every part's gameplay values as numbers and "
                + "hashes) into the KSP folder, and says how this install stands against the newest race content table.")]
        public void DumpRaceContent()
        {
            string gameData = Path.Combine(KSPUtil.ApplicationRootPath, "GameData");
            var dump = new RaceContentDump();
            foreach (string folder in Directory.GetDirectories(gameData).Select(Path.GetFileName).OrderBy(f => f, StringComparer.Ordinal))
                dump.Add("folder", folder);

            // The read RDTechTree.LoadTechTree makes from the database (decompiled GetTechNodesFromDB).
            ConfigNode[] trees = GameDatabase.Instance.GetConfigNodes("TechTree");
            dump.Add("trees", trees.Length.ToString());
            dump.AddTree("node", trees.SelectMany(t => t.GetNodes("RDNode")));
            string stockTree = Path.Combine(Path.Combine(Path.Combine(gameData, "Squad"), "Resources"), "TechTree.cfg");
            dump.AddTree("stockNode", ConfigNode.Load(stockTree).GetNodes("TechTree").SelectMany(t => t.GetNodes("RDNode")));
            foreach (ConfigNode upgrade in GameDatabase.Instance.GetConfigNodes("PARTUPGRADE"))
                dump.AddUpgrade(upgrade);
            foreach (ConfigNode experiment in GameDatabase.Instance.GetConfigNodes("EXPERIMENT_DEFINITION"))
                dump.AddExperiment(experiment);
            foreach (CelestialBody body in FlightGlobals.Bodies)
            {
                CelestialBodyScienceParams s = body.scienceValues;
                dump.AddBody(body.bodyName, s.LandedDataValue, s.SplashedDataValue, s.FlyingLowDataValue, s.FlyingHighDataValue,
                    s.InSpaceLowDataValue, s.InSpaceHighDataValue, s.RecoveryValue);
            }

            // As the game holds them: of two definitions of one name stock keeps the first (PartResourceDefinitionList.Add).
            var resources = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (PartResourceDefinition r in PartResourceLibrary.Instance.resourceDefinitions)
                resources[GameplayFingerprint.Clean(r.name)] = RaceContentTable.ResourceValues(r.density, r.unitCost, r.specificHeatCapacity,
                    r.resourceFlowMode.ToString(), r.resourceTransferMode.ToString());
            foreach (KeyValuePair<string, string> r in resources.OrderBy(r => r.Key, StringComparer.Ordinal))
                dump.AddResource(r.Key, r.Value);

            RaceContentTable table = null;
            string id = RaceContentTables.CurrentId;
            if (id != null)
                RaceContentTables.TryGet(id, out table);
            HashSet<string> changedResources = table?.ChangedResources(resources);
            var stock = new Dictionary<string, bool>(StringComparer.Ordinal);
            var changed = new List<string>();
            int parts = 0, unlisted = 0;
            foreach (AvailablePart part in PartLoader.LoadedPartsList.Where(p => p?.partConfig != null)
                .OrderBy(p => p.name, StringComparer.Ordinal))
            {
                GameplayValues values = RaceContentDump.ReadStock(part.partConfig, part.cost, name => IsStock(name, stock));
                dump.AddPart(part.name, part.partUrl ?? "", part.TechRequired ?? "", part.entryCost, values);
                parts++;
                RaceContentPart known = null;
                if (table != null && !table.Parts.TryGetValue(part.name, out known))
                    unlisted++;
                RacePartMatch match = known?.Match(values, part.TechRequired ?? "", part.entryCost, changedResources);
                if (match != null && match.Changes.Count + match.ChangedVariants.Count > 0)
                    changed.Add(part.name + "(" + string.Join(",", match.Changes.Concat(match.ChangedVariants)) + ")");
            }

            string path = Path.Combine(KSPUtil.ApplicationRootPath, DumpFileName);
            File.WriteAllText(path, string.Join("\n", dump.Lines) + "\n", new UTF8Encoding(false));
            InGameAssert.IsGreaterThan(parts, 300, "the stock game alone has more parts");
            ParsekLog.Info(Tag, "Race content dump: parts=" + parts + " lines=" + dump.Lines.Count + " trees=" + trees.Length
                + " path=" + path);
            if (table == null)
            {
                ParsekLog.Info(Tag, "Race content compare: table=none");
                return;
            }
            List<string> tree = dump.CompareTree(table);
            ParsekLog.Info(Tag, "Race content compare: table=" + id + " changedParts=" + changed.Count + " treeLines=" + tree.Count
                + " unlistedParts=" + unlisted + " first=" + string.Join("; ", changed.Concat(tree).Take(5)));
        }

        // The class behind the name, as Part.AddModule finds it, is one of KSP's own.
        private static bool IsStock(string moduleName, Dictionary<string, bool> known)
        {
            bool isStock;
            if (!known.TryGetValue(moduleName, out isStock))
            {
                Type type = AssemblyLoader.GetClassByName(typeof(PartModule), moduleName);
                known[moduleName] = isStock = type != null && type.Assembly == typeof(PartModule).Assembly;
            }
            return isStock;
        }
    }
}
