using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using CommNet;

namespace Parsek
{
    /// <summary>What a new race records of this install and of the difficulty chosen for it.</summary>
    internal static class RaceInstallFacts
    {
        // ReStock+ ships no plugin of its own, so its folder is what tells it is there.
        private const string RestockPlusFolder = "ReStockPlus";

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static RaceInstall Read(Game.Modes mode, GameParameters parameters, GameCalendar calendar)
        {
            string root = KSPUtil.ApplicationRootPath;
            return new RaceInstall
            {
                UtcNow = DateTime.UtcNow,
                GameMode = mode.ToString(),
                Difficulty = ReadDifficulty(parameters.Flight, parameters.Difficulty, parameters.Career,
                    parameters.CustomParams<GameParameters.AdvancedParams>(), parameters.CustomParams<CommNetParams>()),
                PartSets = ReadPartSets(Path.Combine(root, "GameData")),
                Calendar = calendar,
                ParsekVersion = typeof(RaceInstallFacts).Assembly.GetName().Version.ToString(3),
                ModList = ReadMods(),
                SavesRootLength = Path.GetFullPath(Path.Combine(root, "saves")).Length,
            };
        }

        /// <summary>The <see cref="RaceDifficulty"/> keys from the five stock settings objects.</summary>
        internal static ConfigNode ReadDifficulty(GameParameters.FlightParams flight,
            GameParameters.DifficultyParams difficulty, GameParameters.CareerParams career,
            GameParameters.AdvancedParams advanced, CommNetParams commNet)
        {
            var node = new ConfigNode(RaceManifestCodec.NodeDifficulty);
            RaceDifficulty.AddTo(node, RaceDifficulty.FlightKeys, key => ReadMember(flight, key));
            RaceDifficulty.AddTo(node, RaceDifficulty.DifficultyKeys, key => ReadMember(difficulty, key));
            RaceDifficulty.AddTo(node, RaceDifficulty.CareerKeys, key => ReadMember(career, key));
            RaceDifficulty.AddTo(node, RaceDifficulty.AdvancedKeys, key => ReadMember(advanced, key));
            RaceDifficulty.AddTo(node, RaceDifficulty.CommNetKeys, key => ReadMember(commNet, key));
            return node;
        }

        // By name, as stock's own GameParameters.ParameterNode.Save reads them.
        private static object ReadMember(object settings, string name)
        {
            FieldInfo field = settings.GetType().GetField(name);
            return field != null ? field.GetValue(settings) : settings.GetType().GetProperty(name)?.GetValue(settings, null);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static string[] ReadPartSets(string gameData)
        {
            var sets = new List<string>();
            if (Expansions.ExpansionsLoader.IsExpansionInstalled("MakingHistory"))
                sets.Add(RacePartSets.MakingHistory);
            if (Expansions.ExpansionsLoader.IsExpansionInstalled("Serenity"))
                sets.Add(RacePartSets.BreakingGround);
            if (Directory.Exists(Path.Combine(gameData, RestockPlusFolder)))
                sets.Add(RacePartSets.RestockPlus);
            return sets.ToArray();
        }

        /// <summary>One <c>MOD</c> node with <c>id</c> and <c>version</c> per loaded plugin, sorted; information only.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static ConfigNode ReadMods()
        {
            var mods = new SortedDictionary<string, string>(StringComparer.Ordinal);
            foreach (AssemblyLoader.LoadedAssembly loaded in AssemblyLoader.loadedAssemblies)
            {
                string id = RaceCfgText.CleanValue(loaded?.name ?? "");
                if (id.Length > 0 && loaded.assembly != null)
                    mods[id] = loaded.assembly.GetName().Version.ToString();
            }
            var list = new ConfigNode(RaceManifestCodec.NodeModList);
            foreach (KeyValuePair<string, string> mod in mods)
            {
                ConfigNode node = list.AddNode("MOD");
                node.AddValue("id", mod.Key);
                node.AddValue("version", mod.Value);
            }
            return list;
        }
    }
}
