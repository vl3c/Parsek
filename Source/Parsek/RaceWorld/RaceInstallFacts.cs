using System;
using System.Collections.Generic;
using System.Globalization;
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
            string root = KSPUtil.ApplicationRootPath, difference;
            RaceSites.CheckKerbinStock(out difference);
            return new RaceInstall
            {
                UtcNow = DateTime.UtcNow,
                GameMode = mode.ToString(),
                Difficulty = ReadDifficulty(parameters),
                PartSets = ReadPartSets(Path.Combine(root, "GameData")),
                Calendar = calendar,
                KerbinDifference = difference,
                ParsekVersion = typeof(RaceInstallFacts).Assembly.GetName().Version.ToString(3),
                ModList = ReadMods(),
                Mods = RaceModProbe.Read(),
                ReadContent = ContentProbe.Seen,
                ReadWorld = ContentProbe.World,
                SavesRootLength = Path.GetFullPath(Path.Combine(root, "saves")).Length,
            };
        }

        /// <summary>What the running game has now; the player may change its difficulty at any time.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static StandingGame ReadRunning(bool testTooling, string contentDiffers)
        {
            GameParameters parameters = HighLogic.CurrentGame?.Parameters;
            return new StandingGame
            {
                // Null in a headless host alone.
                Mods = AssemblyLoader.loadedAssemblies == null ? null : ReadMods(),
                Difficulty = parameters == null ? null : ReadDifficulty(parameters),
                TestTooling = testTooling,
                ContentDiffers = contentDiffers,
            };
        }

        private static ConfigNode ReadDifficulty(GameParameters parameters)
        {
            return ReadDifficulty(parameters.Flight, parameters.Difficulty, parameters.Career,
                parameters.CustomParams<GameParameters.AdvancedParams>(), parameters.CustomParams<CommNetParams>());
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

        /// <summary>
        /// The settings a joiner's game is created with: the mode's defaults with the race's
        /// difficulty over them. Null with <paramref name="problem"/> when that does not read
        /// (<see cref="ApplyDifficulty"/>).
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static GameParameters BuildParameters(Game.Modes mode, RaceManifest race, out string problem)
        {
            GameParameters parameters = GameParameters.GetDefaultParameters(mode, GameParameters.Preset.Normal);
            problem = ApplyDifficulty(race.Difficulty, race.DifficultyDigest, parameters.Flight, parameters.Difficulty,
                parameters.Career, parameters.CustomParams<GameParameters.AdvancedParams>(),
                parameters.CustomParams<CommNetParams>());
            // What stock's difficulty panel calls settings that are no preset of its own.
            parameters.preset = GameParameters.Preset.Custom;
            return problem == null ? parameters : null;
        }

        /// <summary>
        /// Sets the <see cref="RaceDifficulty"/> keys of the five stock settings objects. Null, or the
        /// key that is missing or does not parse, or <c>digest</c> when what was set is not what the
        /// race's digest stands for: such a game would play by other rules than its rivals'.
        /// </summary>
        internal static string ApplyDifficulty(ConfigNode difficulty, string digest, GameParameters.FlightParams flight,
            GameParameters.DifficultyParams stock, GameParameters.CareerParams career,
            GameParameters.AdvancedParams advanced, CommNetParams commNet)
        {
            string bad = Apply(difficulty, RaceDifficulty.FlightKeys, flight)
                ?? Apply(difficulty, RaceDifficulty.DifficultyKeys, stock)
                ?? Apply(difficulty, RaceDifficulty.CareerKeys, career)
                ?? Apply(difficulty, RaceDifficulty.AdvancedKeys, advanced)
                ?? Apply(difficulty, RaceDifficulty.CommNetKeys, commNet);
            if (bad != null)
                return bad;
            return RaceDifficulty.Digest(ReadDifficulty(flight, stock, career, advanced, commNet)) == digest ? null : "digest";
        }

        /// <summary>
        /// Sets the nine progression settings (<see cref="RaceDifficultyHold"/>) that differ from
        /// <paramref name="race"/> back to it, and returns those as <c>key:value</c>, the value they had.
        /// </summary>
        internal static List<string> SetProgressionBack(ConfigNode race, GameParameters.DifficultyParams stock,
            GameParameters.CareerParams career, GameParameters.AdvancedParams advanced)
        {
            var changed = new List<string>();
            SetBack(race, RaceDifficultyHold.DifficultyKeys, stock, changed);
            SetBack(race, RaceDifficultyHold.CareerKeys, career, changed);
            SetBack(race, RaceDifficultyHold.AdvancedKeys, advanced, changed);
            return changed;
        }

        private static void SetBack(ConfigNode race, string[] keys, object settings, List<string> changed)
        {
            foreach (string key in keys)
            {
                object before = ReadMember(settings, key);
                Apply(race, new[] { key }, settings);
                if (!Equals(before, ReadMember(settings, key)))
                    changed.Add(key + ":" + Convert.ToString(before, CultureInfo.InvariantCulture));
            }
        }

        private static string Apply(ConfigNode difficulty, string[] keys, object settings)
        {
            foreach (string key in keys)
            {
                FieldInfo field = settings.GetType().GetField(key);
                PropertyInfo property = field == null ? settings.GetType().GetProperty(key) : null;
                object value;
                if (!RaceDifficulty.TryParse(difficulty.GetValue(key), field != null ? field.FieldType : property.PropertyType, out value))
                    return key;
                if (field != null)
                    field.SetValue(settings, value);
                else
                    property.SetValue(settings, value, null);
            }
            return null;
        }

        // By name, as stock's own GameParameters.ParameterNode.Save reads them.
        internal static object ReadMember(object settings, string name)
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
                ConfigNode node = list.AddNode(RaceManifestCodec.NodeMod);
                node.AddValue(RaceManifestCodec.KeyModId, mod.Key);
                node.AddValue(RaceManifestCodec.KeyModVersion, mod.Value);
            }
            return list;
        }
    }
}
