using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using KSP.Localization;

namespace Parsek
{
    /// <summary>
    /// What this install has, for the race's check of the mods, the tree, the parts, the physics settings and the
    /// planets (<see cref="RaceContentCheck"/>). The tree and the parts are
    /// read once per process: mods do not change without a restart, and the parts and the config database
    /// are loaded before the main menu. The physics settings and the planets are read at every question
    /// (<see cref="WorldValuesProbe"/>).
    /// </summary>
    internal static class ContentProbe
    {
        private const string Tag = "Race";

        /// <summary>Stock's own tree, from the KSP folder (decompiled <c>RDTechTree.backupTechTreeUrl</c>).</summary>
        private const string StockTree = "GameData/Squad/Resources/TechTree.cfg";

        private static RaceContentSeen seen;

        // The last answer: a scene's session asks again what the load has just asked.
        private static string heldFor;
        private static RaceContentDiff held;

        /// <summary>Test seam: replaces the live install.</summary>
        internal static Func<RaceContentSeen> ReadForTesting;

        /// <summary>Test seam: replaces the live physics settings and planets.</summary>
        internal static Func<RaceWorldReading> ReadWorldForTesting;

        internal static void ResetForTesting()
        {
            ReadForTesting = null;
            ReadWorldForTesting = null;
            seen = null;
            heldFor = null;
            held = null;
        }

        /// <summary>
        /// How this install differs from the race's content table; nothing for a race that names none.
        /// An install that cannot be read differs too, and is read again at the next question
        /// (<see cref="RaceContentDiff.OnlyUnread"/>).
        /// </summary>
        /// <param name="bypassEntryCost">The game's own entry purchase bypass.</param>
        internal static RaceContentDiff DiffFor(string tableId, string gameMode, string[] partSets, bool bypassEntryCost)
        {
            if (tableId == null)
                return RaceContentDiff.None;
            List<RaceInstalledMod> mods = null;
            try
            {
                mods = RaceModProbe.Read();
            }
            catch (Exception ex)
            {
                ParsekLog.Error(Tag, "Reading the mods of this install: " + ex);
            }
            return RaceContentCheck.WithMods(DiffWithoutMods(tableId, gameMode, partSets, bypassEntryCost), RaceModCheck.ModsOf(tableId), mods);
        }

        private static RaceContentDiff DiffWithoutMods(string tableId, string gameMode, string[] partSets, bool bypassEntryCost)
        {
            RaceContentDiff content = ContentDiffFor(tableId, gameMode, partSets, bypassEntryCost);
            RaceContentTable table = null;
            RaceWorldReading world = null;
            try
            {
                // One that does not read is said already, by the tree and the parts.
                if (!RaceContentTables.TryGet(tableId, out table))
                    return content;
                world = World();
            }
            catch (Exception ex)
            {
                ParsekLog.Error(Tag, "Reading the physics settings and the planets: " + ex);
                if (table == null)
                    return content;
            }
            return RaceContentCheck.WithWorld(content, table, world);
        }

        private static RaceContentDiff ContentDiffFor(string tableId, string gameMode, string[] partSets, bool bypassEntryCost)
        {
            string asked = string.Join("|", tableId, gameMode, bypassEntryCost ? "bypass" : "costs", string.Join(",", partSets));
            if (asked == heldFor)
                return held;
            try
            {
                RaceContentTable table;
                if (!RaceContentTables.TryGet(tableId, out table))
                    throw new InvalidDataException("no table " + tableId);
                held = RaceContentCheck.Compare(table, Seen(), gameMode, bypassEntryCost, partSets);
            }
            catch (Exception ex)
            {
                // Every config a mod changed is read here.
                ParsekLog.Error(Tag, "Reading this install's tree and parts: " + ex);
                return RaceContentCheck.Unreadable(ex.GetType().Name);
            }
            heldFor = asked;
            return held;
        }

        /// <summary>What this install has, read once per process. Throws when it cannot be read.</summary>
        internal static RaceContentSeen Seen()
        {
            return seen ?? (seen = ReadForTesting != null ? ReadForTesting() : ReadInstall());
        }

        /// <summary>The physics settings and the planets as they are now. Throws when they cannot be read.</summary>
        internal static RaceWorldReading World()
        {
            return ReadWorldForTesting != null ? ReadWorldForTesting() : WorldValuesProbe.Read();
        }

        internal static RaceContentDiff DiffFor(RaceLink link, bool bypassEntryCost)
        {
            return DiffFor(link.ContentTableId, link.GameMode, link.PartSets, bypassEntryCost);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static RaceContentSeen ReadInstall()
        {
            Stopwatch watch = Stopwatch.StartNew();
            var install = new RaceContentSeen { Resources = ReadResources() };
            foreach (ConfigNode node in ReadTree())
            {
                RaceTechNode read = RaceTechNode.Read(node);
                install.Nodes.Add(read);
                AddTitle(install, RaceContentCheck.TitleNode, read.Id, node.GetValue("title"));
            }
            foreach (ConfigNode upgrade in GameDatabase.Instance.GetConfigNodes("PARTUPGRADE"))
            {
                string id = GameplayFingerprint.Clean(upgrade.GetValue("name"));
                install.Upgrades[id] = RaceContentTable.UpgradeValues(upgrade);
                AddTitle(install, RaceContentCheck.TitleUpgrade, id, upgrade.GetValue("title"));
            }
            foreach (ConfigNode experiment in GameDatabase.Instance.GetConfigNodes("EXPERIMENT_DEFINITION"))
            {
                string id = GameplayFingerprint.Clean(experiment.GetValue("id"));
                install.Experiments[id] = RaceContentTable.ExperimentValues(experiment);
                AddTitle(install, RaceContentCheck.TitleExperiment, id, experiment.GetValue("title"));
            }
            foreach (KeyValuePair<string, string> body in ReadBodies())
                install.Bodies[body.Key] = body.Value;
            foreach (PartResourceDefinition resource in PartResourceLibrary.Instance.resourceDefinitions)
                AddTitle(install, RaceContentCheck.TitleResource, GameplayFingerprint.Clean(resource.name), resource.displayName);
            foreach (AvailablePart part in PartLoader.LoadedPartsList)
            {
                if (part?.partConfig == null)
                    continue;
                install.Parts.Add(new RaceSeenPart
                {
                    Name = part.name, Title = string.IsNullOrEmpty(part.title) ? part.name : part.title,
                    Node = part.TechRequired ?? "", EntryCost = part.entryCost,
                    Values = GameplayFingerprint.Read(part.partConfig, part.cost), FolderName = RaceModProbe.FolderOf(part),
                });
            }
            foreach (string module in install.Parts.SelectMany(p => p.Values.Modules).Select(m => m.Name).Distinct())
            {
                string folder = RaceModProbe.FolderOfModule(module);
                if (folder != null)
                    install.ModuleFolders[module] = folder;
            }
            ParsekLog.Info(Tag, string.Format(CultureInfo.InvariantCulture,
                "Content read: nodes={0} parts={1} upgrades={2} experiments={3} resources={4} bodies={5} ms={6:F0}",
                install.Nodes.Count, install.Parts.Count, install.Upgrades.Count, install.Experiments.Count,
                install.Resources.Count, install.Bodies.Count, watch.Elapsed.TotalMilliseconds));
            return install;
        }

        private static void AddTitle(RaceContentSeen install, string kind, string id, string title)
        {
            install.Titles[RaceContentSeen.TitleKey(kind, id)] = Localizer.Format(title ?? "");
        }

        /// <summary>
        /// The nodes of every <c>TechTree</c> in the config database, which stock makes one tree of, else
        /// of stock's file: what <c>RDTechTree.LoadTechTree</c> reads (decompiled KSP 1.12.5). That
        /// method is not called, because it keeps what it read in the running game.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static List<ConfigNode> ReadTree()
        {
            ConfigNode[] trees = GameDatabase.Instance.GetConfigNodes("TechTree");
            if (trees.Length == 0)
                trees = ConfigNode.Load(KSPUtil.ApplicationRootPath + StockTree).GetNodes("TechTree");
            return trees.SelectMany(tree => tree.GetNodes("RDNode")).ToList();
        }

        /// <summary>Each body's science multipliers (<see cref="RaceContentTable.BodyValues"/>) by its name.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static Dictionary<string, string> ReadBodies()
        {
            var bodies = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (CelestialBody body in FlightGlobals.Bodies)
            {
                CelestialBodyScienceParams s = body.scienceValues;
                bodies[GameplayFingerprint.Clean(body.bodyName)] = RaceContentTable.BodyValues(s.LandedDataValue, s.SplashedDataValue,
                    s.FlyingLowDataValue, s.FlyingHighDataValue, s.InSpaceLowDataValue, s.InSpaceHighDataValue, s.RecoveryValue);
            }
            return bodies;
        }

        /// <summary>
        /// Each resource's <see cref="RaceContentTable.ResourceValues"/> by its name, as the game holds
        /// them: of two definitions of one name stock keeps the first (<c>PartResourceDefinitionList.Add</c>).
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static Dictionary<string, string> ReadResources()
        {
            var resources = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (PartResourceDefinition r in PartResourceLibrary.Instance.resourceDefinitions)
                resources[GameplayFingerprint.Clean(r.name)] = RaceContentTable.ResourceValues(r.density, r.unitCost, r.specificHeatCapacity,
                    r.resourceFlowMode.ToString(), r.resourceTransferMode.ToString());
            return resources;
        }
    }
}
