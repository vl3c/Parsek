using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// Recovers a part's ORIGINAL (pre-ModuleManager) effects definition from the
    /// pristine .cfg file on disk. ModuleManager patches GameDatabase nodes in memory
    /// only, so the source file still carries the stock EFFECTS node and legacy fx_*
    /// keys that Waterfall config packs delete from <c>partInfo.partConfig</c>.
    /// Used by the ghost FX builders when <see cref="WaterfallCompat"/> opens the gate.
    /// Results are cached per runtime part name (one disk read per part type per session).
    /// </summary>
    internal static class PristinePartFxResolver
    {
        /// <summary>Pristine FX-relevant data extracted from one PART node.</summary>
        internal sealed class PristinePartFxData
        {
            /// <summary>True when the PART node was located in the pristine file.</summary>
            public bool Found;
            public string SourcePath;
            /// <summary>Pristine EFFECTS node; null when the part never had one.</summary>
            public ConfigNode EffectsNode;
            /// <summary>
            /// Per-ordinal effect group names of the pristine ModuleEngines* modules
            /// (ordinal among engine modules, matching the live midx contract).
            /// Empty set = no named effects (FilterEffectGroups then keeps all groups).
            /// </summary>
            public List<HashSet<string>> EngineModuleEffectNames = new List<HashSet<string>>();
            /// <summary>Per-ordinal runningEffectName of the pristine ModuleRCS* modules.</summary>
            public List<string> RcsRunningEffectNames = new List<string>();
            /// <summary>
            /// Pristine legacy top-level fx_* key names that represent running/power
            /// exhaust FX (transients excluded). The key name doubles as the stock FX
            /// prefab name resolved via GhostVisualBuilder.FindFxPrefab.
            /// </summary>
            public List<string> LegacyFxPrefabNames = new List<string>();
            /// <summary>The pristine ModuleCargoBay node; null when the part has none.</summary>
            public ConfigNode CargoBayNode;
        }

        private static readonly Dictionary<string, PristinePartFxData> cacheByPartName =
            new Dictionary<string, PristinePartFxData>(System.StringComparer.Ordinal);

        /// <summary>Test seam: maps a config file path to a parsed root node.</summary>
        internal static System.Func<string, ConfigNode> LoadFileRootOverrideForTesting;

        private static readonly string[] EngineEffectNameKeys =
            { "runningEffectName", "powerEffectName", "spoolEffectName", "directThrottleEffectName" };

        /// <summary>
        /// Returns the pristine FX data for a part, loading and parsing its source cfg
        /// on first request. Never returns null; check <c>Found</c>.
        /// </summary>
        internal static PristinePartFxData GetForPart(string runtimePartName, string configFileFullName)
        {
            if (string.IsNullOrEmpty(runtimePartName))
            {
                ParsekLog.Verbose("WaterfallCompat",
                    "GetForPart skipped: empty runtime part name (no pristine lookup possible)");
                return new PristinePartFxData { SourcePath = configFileFullName };
            }

            if (cacheByPartName.TryGetValue(runtimePartName, out PristinePartFxData cached))
                return cached;

            PristinePartFxData data;
            ConfigNode fileRoot = LoadFileRoot(runtimePartName, configFileFullName);
            if (fileRoot == null)
            {
                data = new PristinePartFxData { SourcePath = configFileFullName };
            }
            else
            {
                TryExtract(fileRoot, runtimePartName, configFileFullName, out data);
            }

            cacheByPartName[runtimePartName] = data;
            return data;
        }

        private static ConfigNode LoadFileRoot(string runtimePartName, string configFileFullName)
        {
            if (string.IsNullOrEmpty(configFileFullName))
            {
                ParsekLog.Warn("WaterfallCompat",
                    $"pristine cfg path unavailable for part '{runtimePartName}' (MM-generated part?); no fallback source");
                return null;
            }

            try
            {
                if (LoadFileRootOverrideForTesting != null)
                    return LoadFileRootOverrideForTesting(configFileFullName);

                if (!System.IO.File.Exists(configFileFullName))
                {
                    ParsekLog.Warn("WaterfallCompat",
                        $"pristine cfg file missing for part '{runtimePartName}': '{configFileFullName}'");
                    return null;
                }

                ConfigNode root = ConfigNode.Load(configFileFullName);
                if (root == null)
                {
                    ParsekLog.Warn("WaterfallCompat",
                        $"pristine cfg failed to parse for part '{runtimePartName}': '{configFileFullName}'");
                }
                return root;
            }
            catch (System.Exception ex)
            {
                ParsekLog.Warn("WaterfallCompat",
                    $"pristine cfg load threw for part '{runtimePartName}' ('{configFileFullName}'): {ex.Message}");
                return null;
            }
        }

        /// <summary>
        /// A part's effects as one EFFECTS node. A part may carry several (Universal Storage's
        /// advanced micro satellite has one per engine) and stock loads each in turn into one list
        /// (PartLoader calls Part.LoadEffects per node; EffectList.LoadEffect loads an effect of a
        /// group and type it already has, and of the same instance name when one is given, over the
        /// earlier one). A part with a single node gets that node back, not a copy.
        /// </summary>
        internal static ConfigNode ReadEffectsNode(ConfigNode partConfig)
        {
            ConfigNode[] effectsNodes = partConfig?.GetNodes("EFFECTS");
            if (effectsNodes == null || effectsNodes.Length == 0)
                return null;
            if (effectsNodes.Length == 1)
                return effectsNodes[0];

            var merged = new ConfigNode("EFFECTS");
            for (int n = 0; n < effectsNodes.Length; n++)
            {
                ConfigNode[] groups = effectsNodes[n].GetNodes();
                for (int g = 0; g < groups.Length; g++)
                {
                    ConfigNode target = merged.GetNode(groups[g].name);
                    if (target == null)
                    {
                        merged.AddNode(groups[g].CreateCopy());
                        continue;
                    }

                    ConfigNode[] effects = groups[g].GetNodes();
                    for (int e = 0; e < effects.Length; e++)
                    {
                        ConfigNode earlier = FindEffectOfSameIdentity(target, effects[e]);
                        if (earlier != null)
                            target.nodes.Remove(earlier);
                        target.AddNode(effects[e].CreateCopy());
                    }
                }
            }
            return merged;
        }

        private static ConfigNode FindEffectOfSameIdentity(ConfigNode group, ConfigNode effect)
        {
            string instanceName = effect.GetValue("name");
            ConfigNode[] candidates = group.GetNodes(effect.name);
            for (int i = 0; i < candidates.Length; i++)
            {
                if (instanceName == null || candidates[i].GetValue("name") == instanceName)
                    return candidates[i];
            }
            return null;
        }

        /// <summary>
        /// Pure extraction: locates the PART node matching the runtime part name
        /// (KSP converts underscores to dots at compile time, so disk names are matched
        /// via diskName.Replace('_','.')) and pulls the FX-relevant pieces.
        /// </summary>
        internal static bool TryExtract(
            ConfigNode fileRoot, string runtimePartName, string sourcePath, out PristinePartFxData data)
        {
            data = new PristinePartFxData { SourcePath = sourcePath };
            if (fileRoot == null || string.IsNullOrEmpty(runtimePartName))
                return false;

            ConfigNode[] partNodes = fileRoot.GetNodes("PART");
            ConfigNode match = FindPartNodeInFile(partNodes, runtimePartName);

            if (match == null)
            {
                ParsekLog.Verbose("WaterfallCompat",
                    $"pristine PART node not found for '{runtimePartName}' in '{sourcePath}' " +
                    $"(partNodesScanned={partNodes.Length})");
                return false;
            }

            data.Found = true;
            data.EffectsNode = ReadEffectsNode(match);
            data.CargoBayNode = System.Array.Find(
                match.GetNodes("MODULE"), m => m.GetValue("name") == nameof(ModuleCargoBay));

            ExtractModuleEffectNames(match, data);

            data.LegacyFxPrefabNames = ParseLegacyFxKeys(match, runtimePartName);

            ParsekLog.Verbose("WaterfallCompat",
                $"pristine FX data extracted for '{runtimePartName}' from '{sourcePath}': " +
                $"effectsGroups={(data.EffectsNode != null ? data.EffectsNode.CountNodes : 0)} " +
                $"engineModules={data.EngineModuleEffectNames.Count} " +
                $"rcsModules={data.RcsRunningEffectNames.Count} " +
                $"legacyFx={data.LegacyFxPrefabNames.Count}");
            return true;
        }

        /// <summary>
        /// Pure extraction of the PART-node search loop: returns the PART node whose
        /// disk name (underscores converted to dots) matches the runtime part name,
        /// or null when none matches.
        /// </summary>
        private static ConfigNode FindPartNodeInFile(ConfigNode[] partNodes, string runtimePartName)
        {
            for (int i = 0; i < partNodes.Length; i++)
            {
                string diskName = partNodes[i].GetValue("name");
                if (string.IsNullOrEmpty(diskName))
                    continue;
                if (string.Equals(diskName.Replace('_', '.'), runtimePartName, System.StringComparison.Ordinal))
                {
                    return partNodes[i];
                }
            }

            return null;
        }

        /// <summary>
        /// Pure extraction of the MODULE-iteration loop: walks the matched PART node's
        /// MODULE children and appends ModuleEngines* / ModuleRCS* effect names to data.
        /// </summary>
        private static void ExtractModuleEffectNames(ConfigNode match, PristinePartFxData data)
        {
            ConfigNode[] moduleNodes = match.GetNodes("MODULE");
            for (int m = 0; m < moduleNodes.Length; m++)
            {
                string moduleName = moduleNodes[m].GetValue("name");
                if (string.IsNullOrEmpty(moduleName))
                    continue;
                if (moduleName.StartsWith("ModuleEngines", System.StringComparison.Ordinal))
                {
                    data.EngineModuleEffectNames.Add(ReadEngineEffectNames(moduleNodes[m]));
                }
                else if (moduleName.StartsWith("ModuleRCS", System.StringComparison.Ordinal))
                {
                    string running = moduleNodes[m].GetValue("runningEffectName");
                    data.RcsRunningEffectNames.Add(string.IsNullOrEmpty(running) ? "running" : running);
                }
            }
        }

        /// <summary>
        /// Reads the named effect groups of one pristine ModuleEngines* node.
        /// Mirrors EngineFxBuilder.GetModuleEffectGroupNames, but from config values
        /// (the live module's fields point at post-MM group names that do not exist
        /// in the pristine EFFECTS node).
        /// </summary>
        internal static HashSet<string> ReadEngineEffectNames(ConfigNode moduleNode)
        {
            var result = new HashSet<string>(System.StringComparer.OrdinalIgnoreCase);
            if (moduleNode == null)
                return result;
            for (int k = 0; k < EngineEffectNameKeys.Length; k++)
            {
                string value = moduleNode.GetValue(EngineEffectNameKeys[k]);
                if (!string.IsNullOrEmpty(value))
                    result.Add(value);
            }
            return result;
        }

        /// <summary>
        /// Parses pristine legacy top-level fx_* keys into FX prefab names.
        /// Keeps running/power exhaust FX only, mirroring the name filtering of the
        /// legacy prefab-children path (ProcessEngineLegacyFx).
        /// </summary>
        /// <summary>
        /// Whether a legacy <c>fx_*</c> effect is a transient one the ghost leaves out: a flameout
        /// or debris effect by its name, and sparks unless stock's running or power group holds
        /// them. The solid boosters name <c>fx_exhaustSparks_yellow</c> in their running group
        /// (Flea, Hammer, Thumper, Kickback, Shrimp, Mite), and stock burns it with the flame; a
        /// flameout's sparks carry the word flameout. Takes the lower-case name. The legacy child loop in EngineFxBuilder reads it too.
        /// </summary>
        internal static bool IsTransientLegacyFx(string lowerName, bool inRunningOrPower)
            => lowerName.Contains("flameout") || lowerName.Contains("debris")
               || (lowerName.Contains("sparks") && !inRunningOrPower);

        internal static List<string> ParseLegacyFxKeys(ConfigNode partNode, string runtimePartName)
        {
            var result = new List<string>();
            if (partNode == null)
                return result;

            int skippedTransient = 0, skippedNonExhaust = 0, skippedEvent = 0, skippedLight = 0;
            for (int v = 0; v < partNode.values.Count; v++)
            {
                string key = partNode.values[v].name;
                if (string.IsNullOrEmpty(key) ||
                    !key.StartsWith("fx_", System.StringComparison.OrdinalIgnoreCase))
                    continue;

                string lower = key.ToLowerInvariant();
                if (IsTransientLegacyFx(
                        lower, LegacyFxValueIncludesRunningOrPower(partNode.values[v].value)))
                {
                    skippedTransient++;
                    continue;
                }
                // fx_exhaustLight_* are Light prefabs, not particles; the legacy-children
                // path skips them via its ParticleSystem null check. ("light" alone would
                // wrongly kill fx_smokeTrail_light.)
                if (lower.Contains("exhaustlight"))
                {
                    skippedLight++;
                    continue;
                }
                if (!lower.Contains("flame") && !lower.Contains("exhaust") && !lower.Contains("smoke"))
                {
                    skippedNonExhaust++;
                    continue;
                }
                if (!LegacyFxValueIncludesRunningOrPower(partNode.values[v].value))
                {
                    skippedEvent++;
                    continue;
                }
                // Duplicate keys are kept intentionally: KSP compiles one FX child per key
                // (Mainsail has two fx_exhaustFlame_yellow_mini verniers), and the stock
                // ghost path clones each child, so multiplicity is part of the look.
                result.Add(key);
            }

            if (result.Count > 0 || skippedTransient > 0 || skippedNonExhaust > 0 ||
                skippedEvent > 0 || skippedLight > 0)
            {
                ParsekLog.Verbose("WaterfallCompat",
                    $"pristine legacy fx_* keys for '{runtimePartName}': kept={result.Count} " +
                    $"skippedTransient={skippedTransient} skippedNonExhaust={skippedNonExhaust} " +
                    $"skippedEvent={skippedEvent} skippedLight={skippedLight}");
            }
            return result;
        }

        /// <summary>
        /// Builds the resolution candidates for a legacy FX prefab name, most specific
        /// first: the exact name, then progressively stripping trailing underscore tokens
        /// (size/variant suffixes) down to the two-token family base. Size-suffixed
        /// variants (fx_exhaustFlame_blue_small, fx_exhaustFlame_yellow_medium) often lose
        /// their donor parts under Waterfall config packs while the generic family prefab
        /// survives on unpatched parts (e.g. SRBs).
        /// </summary>
        internal static List<string> BuildLegacyFxNameCandidates(string name)
        {
            var result = new List<string>();
            if (string.IsNullOrEmpty(name))
                return result;

            result.Add(name);
            string[] tokens = name.Split('_');
            for (int len = tokens.Length - 1; len >= 2; len--)
            {
                string candidate = string.Join("_", tokens, 0, len);
                if (!result.Contains(candidate))
                    result.Add(candidate);
            }
            return result;
        }

        /// <summary>
        /// Legacy fx_* values are "x, y, z, dx, dy, dz, event[, event...]". Returns true
        /// when any non-numeric token is running/power, or when no event tokens exist.
        /// </summary>
        internal static bool LegacyFxValueIncludesRunningOrPower(string value)
        {
            if (string.IsNullOrEmpty(value))
                return true;

            string[] tokens = value.Split(',');
            bool sawEventToken = false;
            for (int i = 0; i < tokens.Length; i++)
            {
                string token = tokens[i].Trim();
                if (token.Length == 0)
                    continue;
                if (float.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out _))
                    continue;
                sawEventToken = true;
                if (string.Equals(token, "running", System.StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(token, "power", System.StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return !sawEventToken;
        }

        internal static void ResetForTesting()
        {
            cacheByPartName.Clear();
            LoadFileRootOverrideForTesting = null;
        }
    }
}
