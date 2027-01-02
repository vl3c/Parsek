using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>One mesh switch module of a part: groups of model objects, of which one is shown.</summary>
    internal sealed class MeshSwitchRule
    {
        internal string ModuleName;
        internal readonly List<List<string>> Groups = new List<List<string>>();
        /// <summary>The group shown; one no group has hides every group's objects.</summary>
        internal int Selected;
        /// <summary>A group none of whose objects is on the model does not count (Firespitter).</summary>
        internal bool DropsMissingGroups;
        /// <summary>A name stands for every object of that name instead of the first.</summary>
        internal bool EveryMatch;

        /// <summary>Pure: the objects to hide and to show, in that order, given which names the model has.</summary>
        internal void Split(Predicate<string> onModel, out List<string> hidden, out List<string> shown)
        {
            hidden = new List<string>();
            shown = new List<string>();
            int index = -1;
            for (int g = 0; g < Groups.Count; g++)
            {
                List<string> found = Groups[g].FindAll(onModel);
                if (found.Count == 0 && DropsMissingGroups) continue;
                index++;
                (index == Selected ? shown : hidden).AddRange(found);
            }
        }
    }

    /// <summary>One texture a texture switch module puts on the first material of some objects.</summary>
    internal sealed class TextureSwitchRule
    {
        internal string ModuleName;
        internal string ObjectName;
        internal bool EveryMatch;
        internal string ShaderProperty;
        internal string TexturePath;
        internal bool IsNormalMap;
    }

    /// <summary>One number (or four, written as a colour) a switch module writes on the first material of
    /// every object of a name.</summary>
    internal sealed class MaterialNumberRule
    {
        internal string ObjectName;
        internal string ShaderProperty;
        internal float[] Values;
    }

    /// <summary>What the switch modules of one part show.</summary>
    internal sealed class GhostSwitchPlan
    {
        internal readonly List<MeshSwitchRule> Meshes = new List<MeshSwitchRule>();
        internal readonly List<TextureSwitchRule> Textures = new List<TextureSwitchRule>();
        internal readonly List<MaterialNumberRule> Numbers = new List<MaterialNumberRule>();
    }

    /// <summary>
    /// Pure rules for the mesh and texture switch modules that are not B9PartSwitch: Firespitter's
    /// (Firespitter 7.17, also in Airplane Plus and SpaceY, and under other names in the Raidernick packs), Interstellar Fuel Switch's (3.30.0),
    /// Bluedog's mirrored parts (1.14.0), the logos and soot of Tundra's Falcon parts (7.2.0), Universal
    /// Storage 2's shapes, solar cells and details (4.0.4), HabTech2's roll-out array mounts (1.1.0), the
    /// single engines of Starship Expansion Project's booster clusters (from its source, 2026-12), Wild
    /// Blue's skin of the old Mole tank (MOLE 1.31), the choices of Buffalo 2, DSEV and Airships, and the objects Feline
    /// Utility Rovers never shows in flight (1.3.6; its switches are <see cref="ModPoseRow"/>s), from their
    /// source or decompiled <c>OnStart</c>. Each leaves the part prefab untouched and applies the saved choice when the part
    /// starts, so the ghost, which clones the prefab, applies the snapshot's choice itself. The module lists come from the part config,
    /// the choice from the snapshot's module of the same name and position among its name.
    /// A repaint during the recording is not followed: the snapshot's look stays.
    /// </summary>
    internal static class GhostMeshSwitches
    {
        internal const string FsMeshSwitch = "FSmeshSwitch";
        internal const string FsTextureSwitch = "FStextureSwitch";
        internal const string FsTextureSwitch2 = "FStextureSwitch2";
        /// <summary>The Raidernick packs' copies of Firespitter's two (BDAnimationModules, its source read).</summary>
        internal const string BdFsMeshSwitch = "BDFSmeshSwitch";
        internal const string BdFsTextureSwitch2 = "BDFStextureSwitch2";
        internal const string IfsMeshSwitch = "InterstellarMeshSwitch";
        internal const string IfsTextureSwitch = "InterstellarTextureSwitch";
        internal const string IfsTextureSwitch2 = "InterstellarTextureSwitch2";
        internal const string BdbSymmetricalPart = "ModuleBdbSymmetricalPart";

        internal const string TundraSoot = "ModuleTundraSoot";

        internal const string UsMeshSwitch = "USMeshSwitch";
        internal const string UsSolarSwitch = "USSolarSwitch";
        internal const string UsGreeble = "USModuleGreeble";
        internal const string UsAdvancedScience = "USAdvancedScience";
        internal const string HabTechUpgrades = "ModuleHabTechSolarPanel";
        internal const string HabTechItem = "ModuleHabTechItem";
        internal const string StarshipEngineSet = "ModuleSEPProceduralEngineGUI";

        internal const string WildBlueTextureSwitch = "WBITextureSwitcher";

        internal const string KerbetrotterMeshHide = "ModuleKerbetrotterMeshHide";
        internal const string KerbetrotterEditorMesh = "ModuleKerbetrotterEditorMesh";
        internal const string WildBlueSubvariants = "WBIModulePartSubvariants";
        internal const string WildBlueDecal = "WBIModuleDecal";
        /// <summary>Of the mod Decals, whose modules Mk-33 adds to its parts.</summary>
        internal const string DecalsMeshSwitch = "WBIMeshSwitcher";
        internal const string WildBlueHexTruss = "WBIHexTruss";
        internal const string WildBlueHexPort = "ModuleHexPort";

        internal static readonly string[] ModuleNames =
        {
            FsMeshSwitch, FsTextureSwitch, FsTextureSwitch2, IfsMeshSwitch, IfsTextureSwitch, IfsTextureSwitch2,
            BdbSymmetricalPart, TundraSoot, UsMeshSwitch, UsSolarSwitch, UsGreeble, UsAdvancedScience, HabTechUpgrades,
            StarshipEngineSet,
            KerbetrotterMeshHide, KerbetrotterEditorMesh,
            BdFsMeshSwitch, BdFsTextureSwitch2, WildBlueTextureSwitch,
            WildBlueSubvariants, WildBlueDecal, DecalsMeshSwitch, ModPartModuleTable.DecalsDecal, ModPartModuleTable.WildBlueNameTag, WildBlueHexTruss, WildBlueHexPort, ModPartModuleTable.ElevatorModuleName,
        };

        private static readonly char[] SemicolonOnly = { ';' };
        private static readonly char[] SemicolonOrComma = { ';', ',' };

        /// <summary>What the part's switch modules show; null for a part without one.
        /// <paramref name="partConfigOf"/> gives the config of a part stored in this one, by its name.</summary>
        internal static GhostSwitchPlan Resolve(
            ConfigNode partConfig, ConfigNode snapshotPart, Func<string, ConfigNode> partConfigOf = null)
        {
            if (partConfig == null) return null;
            GhostSwitchPlan plan = null;
            Dictionary<string, int> seen = null;
            ConfigNode firstSubvariants = null, firstSwitcher = null;
            foreach (ConfigNode module in partConfig.GetNodes("MODULE"))
            {
                string name = module.GetValue("name");
                if (name == null || Array.IndexOf(ModuleNames, name) < 0) continue;
                if (plan == null)
                {
                    plan = new GhostSwitchPlan();
                    seen = new Dictionary<string, int>(StringComparer.Ordinal);
                }
                seen.TryGetValue(name, out int ordinal);
                seen[name] = ordinal + 1;
                ConfigNode saved = FindModule(snapshotPart, name, ordinal);
                if (name == UsGreeble) AddDetails(plan, module, saved, snapshotPart);
                else if (name == HabTechUpgrades) AddUpgradeMounts(plan, module, saved, partConfigOf);
                else if (name == WildBlueSubvariants)
                    AddSubvariant(plan, module, firstSubvariants = firstSubvariants ?? module, saved);
                else if (name == DecalsMeshSwitch)
                    AddSwitcher(plan, firstSwitcher = firstSwitcher ?? module, saved);
                else Add(plan, name, module, saved);
            }
            return plan;
        }

        private static void Add(GhostSwitchPlan plan, string name, ConfigNode config, ConfigNode saved)
        {
            switch (name)
            {
                case FsMeshSwitch:
                case BdFsMeshSwitch:
                case IfsMeshSwitch:
                    plan.Meshes.Add(MeshRule(name, config, saved));
                    break;
                case BdbSymmetricalPart:
                    plan.Meshes.Add(SideRule(config, saved));
                    break;
                case StarshipEngineSet:
                    AddEngineSets(plan, config, saved);
                    break;
                case TundraSoot:
                    AddSootAndDecals(plan, config, saved);
                    break;
                case UsMeshSwitch:
                    AddShapes(plan, config, saved);
                    break;
                case UsSolarSwitch:
                    if (!IsTrue(config.GetValue("SolarPanelsLocked")))
                        AddShown(plan, name, config.GetValue("solarMeshTransformName"),
                            IsTrue(saved?.GetValue("IsActive") ?? config.GetValue("IsActive")), true);
                    break;
                case UsAdvancedScience:
                    AddShown(plan, name, config.GetValue("greebleTransform"),
                        IsTrue(saved?.GetValue("greeblesActive") ?? config.GetValue("greeblesActive") ?? "True"), false);
                    break;
                case KerbetrotterMeshHide:
                case KerbetrotterEditorMesh:
                    // The second is the editor's direction arrow.
                    bool inFlight = name == KerbetrotterEditorMesh && IsTrue(config.GetValue("availableInFlight") ?? "True");
                    foreach (string target in (config.GetValue("transformNames") ?? string.Empty).Split(','))
                        AddShown(plan, name, target, inFlight, true);
                    break;
                case FsTextureSwitch2:
                case BdFsTextureSwitch2:
                    AddListedTextures(plan, name, config, saved, SemicolonOnly);
                    break;
                case IfsTextureSwitch2:
                    AddListedTextures(plan, name, config, saved, SemicolonOrComma);
                    break;
                default:
                    if (!AddWildBlue(plan, name, config, saved)) AddNodeTextures(plan, name, config, saved);
                    break;
            }
        }

        /// <summary>Wild Blue's modules; false for any other.</summary>
        private static bool AddWildBlue(GhostSwitchPlan plan, string name, ConfigNode config, ConfigNode saved)
        {
            switch (name)
            {
                case WildBlueTextureSwitch:
                    AddWildBlueTextures(plan, config, saved);
                    return true;
                case WildBlueDecal:
                    AddDecal(plan, config, saved);
                    return true;
                case ModPartModuleTable.WildBlueNameTag:
                    AddSign(plan, name, "nameTagTransforms", "nameTagURL", config, saved);
                    return true;
                case ModPartModuleTable.DecalsDecal:
                    AddSign(plan, name, "decalTransforms", "decalURL", config, saved);
                    return true;
                case WildBlueHexTruss:
                    AddTruss(plan, config, saved);
                    return true;
                case WildBlueHexPort:
                    AddHexPort(plan, config, saved);
                    return true;
                case ModPartModuleTable.ElevatorModuleName:
                    // The lift shows its railings only while its floor moves.
                    AddShown(plan, name, config.GetValue("railingsTransformName"), false, false);
                    return true;
                default:
                    return false;
            }
        }

        private static MeshSwitchRule MeshRule(string name, ConfigNode config, ConfigNode saved)
        {
            bool firespitter = name == FsMeshSwitch || name == BdFsMeshSwitch;
            var rule = new MeshSwitchRule
            {
                ModuleName = name, DropsMissingGroups = firespitter,
                Selected = ReadIndex("selectedObject", config, saved),
            };
            foreach (string group in (config.GetValue("objects") ?? string.Empty).Split(SemicolonOnly))
            {
                var names = new List<string>();
                foreach (string item in group.Split(',')) names.Add(item.Trim());
                rule.Groups.Add(names);
            }
            if (firespitter) return rule;

            // Interstellar's choices are the display names; a group past them is never shown, and the
            // choices may be sorted by their index names.
            List<string> display = Names(config.GetValue("objectDisplayNames"), SemicolonOrComma, null);
            List<string> index = Names(config.GetValue("indexNames"), SemicolonOrComma, null);
            var order = new List<int>();
            for (int i = 0; i < display.Count; i++) order.Add(i);
            if (IsTrue(config.GetValue("orderByIndexNames")))
                order.Sort((a, b) =>
                {
                    int byName = string.CompareOrdinal(IndexName(index, display, a), IndexName(index, display, b));
                    return byName != 0 ? byName : a.CompareTo(b);
                });
            rule.Selected = rule.Selected >= 0 && rule.Selected < order.Count ? order[rule.Selected] : -1;
            return rule;
        }

        private static string IndexName(List<string> index, List<string> display, int i)
            => i < index.Count ? index[i] : display[i];

        private static MeshSwitchRule SideRule(ConfigNode config, ConfigNode saved)
        {
            string side = saved?.GetValue("isSideA") ?? config.GetValue("isSideA");
            var rule = new MeshSwitchRule
            {
                ModuleName = BdbSymmetricalPart, EveryMatch = true, Selected = side == null || IsTrue(side) ? 0 : 1,
            };
            rule.Groups.Add(new List<string> { (config.GetValue("transformNameA") ?? string.Empty).Trim() });
            rule.Groups.Add(new List<string> { (config.GetValue("transformNameB") ?? string.Empty).Trim() });
            return rule;
        }

        /// <summary><c>WBIModulePartSubvariants.OnStart</c> (WildBlueCore in Buffalo 2 1.12.1): each object the
        /// chosen variant lists is shown or hidden, the others stay. A part saved before anything was
        /// chosen has the base variant. The textures go on the first object of each name (Sunk Works Maritime's
        /// boat hulls); its mesh sets, which no part read has, are not followed.
        /// In the game every module of a part offers the variants of its first one (lane PP-160: a cargo bay's
        /// second selector, for its end caps, logs the door sets and never hides a cap), so
        /// <paramref name="listed"/> is that first module's config; a base variant not among them is not
        /// applied.</summary>
        private static void AddSubvariant(GhostSwitchPlan plan, ConfigNode config, ConfigNode listed, ConfigNode saved)
        {
            ConfigNode[] variants = Array.FindAll(listed.GetNodes("VARIANT"), v => !string.IsNullOrEmpty(v.GetValue("name")));
            int chosen = IsTrue(saved?.GetValue("variantApplied")) ? ReadIndex("variantIndex", config, saved)
                : Array.FindIndex(variants, v => v.GetValue("name") == config.GetValue("baseVariant"));
            if (chosen < 0 || chosen >= variants.Length) return;
            AddListed(plan, WildBlueSubvariants, variants[chosen].GetNode("GAMEOBJECTS"));
            ConfigNode textures = variants[chosen].GetNode("TEXTURES");
            if (textures == null) return;
            string picture = textures.GetValue("mainTextureURL"), bumps = textures.GetValue("bumpMapURL");
            foreach (string target in textures.GetValues("transformName"))
            {
                if (!string.IsNullOrEmpty(picture)) AddTexture(plan, WildBlueSubvariants, target.Trim(), false, "_MainTex", picture, false);
                if (!string.IsNullOrEmpty(bumps)) AddTexture(plan, WildBlueSubvariants, target.Trim(), false, "_BumpMap", bumps, true);
            }
        }

        /// <summary><c>WBIModuleDecal.OnStart</c> (WildBlueCore in Buffalo 2 1.12.1): the flags or logos of one
        /// button, drawn or not, with the chosen picture. A flag with a reversed twin then draws one of the two,
        /// also when it was switched off.</summary>
        private static void AddDecal(GhostSwitchPlan plan, ConfigNode config, ConfigNode saved)
        {
            bool shown = IsTrue(saved?.GetValue("isVisible") ?? config.GetValue("isVisible"));
            string picture = saved?.GetValue("decalURL") ?? config.GetValue("decalURL");
            foreach (string target in Names(config.GetValue("decalTransforms"), SemicolonOnly, null))
            {
                AddShown(plan, WildBlueDecal, target, shown, true);
                if (!string.IsNullOrEmpty(picture)) AddTexture(plan, WildBlueDecal, target, true, "_MainTex", picture, false);
            }
            string normal = config.GetValue("normalDecalTransformName"), reversed = config.GetValue("reversedDecalTransformName");
            if (string.IsNullOrEmpty(normal) || string.IsNullOrEmpty(reversed)) return;
            bool isReversed = IsTrue(saved?.GetValue("isReversed") ?? config.GetValue("isReversed"));
            AddShown(plan, WildBlueDecal, normal, !isReversed, true);
            AddShown(plan, WildBlueDecal, reversed, isReversed, true);
        }

        /// <summary><c>WBIMeshSwitcher.updateMeshes</c> (Decals 0.5.3): each object the chosen set lists is shown
        /// or hidden, the first of its name; the others stay. Every module of a part takes the sets of its first
        /// one, <paramref name="listed"/>, and the config's base set counts for nothing.</summary>
        private static void AddSwitcher(GhostSwitchPlan plan, ConfigNode listed, ConfigNode saved)
        {
            ConfigNode[] sets = listed.GetNodes("VARIANT");
            int chosen = Math.Max(0, ReadIndex("selectedIndex", listed, saved));
            AddListed(plan, DecalsMeshSwitch, chosen < sets.Length ? sets[chosen].GetNode("GAMEOBJECTS") : null);
        }

        private static void AddListed(GhostSwitchPlan plan, string name, ConfigNode objects)
        {
            if (objects == null) return;
            var rule = new MeshSwitchRule { ModuleName = name };
            var hidden = new List<string>();
            rule.Groups.Add(new List<string>());
            rule.Groups.Add(hidden);
            foreach (ConfigNode.Value entry in objects.values)
                (IsTrue(entry.value) ? rule.Groups[0] : hidden).Add(entry.name.Trim());
            plan.Meshes.Add(rule);
        }

        /// <summary><c>WBINameTag.ChangeNameTag</c> (WildBlueTools and WBIWidgets) and
        /// <c>WBIDecal.ChangeDecal</c> (Decals 0.5.3), one code under two names: every object of each listed name
        /// shown or hidden, with the chosen picture. The mod reads <c>alwaysVisible</c> for its button alone.</summary>
        private static void AddSign(GhostSwitchPlan plan, string name, string listField, string pictureField,
            ConfigNode config, ConfigNode saved)
        {
            bool shown = IsTrue(saved?.GetValue("isVisible") ?? config.GetValue("isVisible"));
            string picture = saved?.GetValue(pictureField) ?? config.GetValue(pictureField);
            foreach (string target in Names(config.GetValue(listField), SemicolonOnly, null))
            {
                AddShown(plan, name, target, shown, true);
                if (!string.IsNullOrEmpty(picture)) AddTexture(plan, name, target, true, "_MainTex", picture, false);
            }
        }

        /// <summary><c>WBIHexTruss.OnStart</c> (DSEV 3.35.2): the chosen option draws the objects it names and
        /// hides the module's others. An option without a name or objects does not count.</summary>
        private static void AddTruss(GhostSwitchPlan plan, ConfigNode config, ConfigNode saved)
        {
            ConfigNode[] options = Array.FindAll(config.GetNodes("OPTION"),
                o => !string.IsNullOrEmpty(o.GetValue("name")) && !string.IsNullOrEmpty(o.GetValue("meshes")));
            int chosen = saved?.GetValue("currentOptionIndex") == null ? -1 : ReadIndex("currentOptionIndex", config, saved);
            if (chosen < 0) chosen = Math.Max(0, Array.FindIndex(options, o => o.GetValue("name") == config.GetValue("defaultOption")));
            if (chosen < options.Length) AddOnly(plan, WildBlueHexTruss, config, options[chosen].GetValue("meshes").Split(SemicolonOnly));
        }

        /// <summary><c>ModuleHexPort.SetVisibleObjects</c> (DSEV 3.35.2): the open or the closed body, and the bracing.</summary>
        private static void AddHexPort(GhostSwitchPlan plan, ConfigNode config, ConfigNode saved)
            => AddOnly(plan, WildBlueHexPort, config,
                IsTrue(saved?.GetValue("showBracing") ?? config.GetValue("showBracing")) ? config.GetValue("bracingObject") : null,
                config.GetValue(IsTrue(saved?.GetValue("showClosedMesh") ?? config.GetValue("showClosedMesh"))
                    ? "closedMeshObject" : "openMeshObject"));

        /// <summary>Of a module's <c>objects</c> only the given ones; with none of them in the list all stay.</summary>
        private static void AddOnly(GhostSwitchPlan plan, string name, ConfigNode config, params string[] shown)
        {
            var rule = new MeshSwitchRule { ModuleName = name };
            rule.Groups.Add(new List<string>());
            rule.Groups.Add(new List<string>());
            foreach (string item in Names(config.GetValue("objects"), SemicolonOnly, null))
                rule.Groups[Array.IndexOf(shown, item) >= 0 ? 0 : 1].Add(item);
            if (rule.Groups[0].Count > 0) plan.Meshes.Add(rule);
        }

        /// <summary>One object, or every one of its name, shown or hidden.</summary>
        private static void AddShown(GhostSwitchPlan plan, string name, string target, bool shown, bool everyMatch)
        {
            if (string.IsNullOrEmpty(target?.Trim())) return;
            var rule = new MeshSwitchRule { ModuleName = name, EveryMatch = everyMatch, Selected = shown ? 0 : -1 };
            rule.Groups.Add(new List<string> { target.Trim() });
            plan.Meshes.Add(rule);
        }

        /// <summary>
        /// The engines and covers the player left on a booster cluster. The module saves a bool for each in
        /// its <c>State</c> node: the names of the groups under <c>Keys</c>, and in the same order under
        /// <c>Values</c> a node with an item a line. An engine's item name is its object's name; a cover's
        /// ITEM names its own. A group the chosen ENGINETYPE does not list is off. Nothing saved: all on, as
        /// the prefab.
        /// </summary>
        private static void AddEngineSets(GhostSwitchPlan plan, ConfigNode config, ConfigNode saved)
        {
            ConfigNode state = saved?.GetNode("State");
            string[] groups = state?.GetNode("Keys")?.GetValues("key");
            ConfigNode items = state?.GetNode("Values");
            if (groups == null || items == null) return;
            ConfigNode[] types = config.GetNodes("ENGINETYPE");
            int chosen = ReadIndex("activeEngineType", config, saved);
            ConfigNode type = chosen >= 0 && chosen < types.Length ? types[chosen] : null;
            var hidden = new List<string>();
            var shown = new List<string>();
            for (int g = 0; g < groups.Length && g < items.nodes.Count; g++)
            {
                bool listed = type == null || Array.IndexOf(type.GetValues("engineSetName"), groups[g]) >= 0
                    || Array.IndexOf(type.GetValues("customSelectableName"), groups[g]) >= 0;
                ConfigNode cover = Array.Find(config.GetNodes("CUSTOMSELECTABLE"), n => n.GetValue("name") == groups[g]);
                foreach (ConfigNode.Value item in items.nodes[g].values)
                {
                    ConfigNode part = cover == null ? null : Array.Find(cover.GetNodes("ITEM"),
                        n => (n.GetValue("name") ?? n.GetValue("transformName")) == item.name);
                    bool on = IsTrue(item.value) != IsTrue(part?.GetValue("invertTransformState"));
                    (listed && on ? shown : hidden).Add(part?.GetValue("transformName") ?? item.name);
                }
            }
            var rule = new MeshSwitchRule { ModuleName = StarshipEngineSet, EveryMatch = true, Selected = 1 };
            rule.Groups.Add(hidden);
            rule.Groups.Add(shown);
            plan.Meshes.Add(rule);
        }

        /// <summary><c>USMeshSwitch.UpdateMesh</c>: a choice past the last group changes nothing.</summary>
        private static void AddShapes(GhostSwitchPlan plan, ConfigNode config, ConfigNode saved)
        {
            string meshes = config.GetValue("MeshTransforms");
            if (string.IsNullOrEmpty(meshes) || string.IsNullOrEmpty(config.GetValue("SwitchID"))) return;
            var rule = new MeshSwitchRule
            {
                ModuleName = UsMeshSwitch, Selected = ReadIndex("CurrentSelection", config, saved),
            };
            foreach (string group in meshes.Split(SemicolonOnly))
                rule.Groups.Add(new List<string>(Array.ConvertAll(group.Split(','), item => item.Trim())));
            if (rule.Selected >= 0 && rule.Selected < rule.Groups.Count) plan.Meshes.Add(rule);
        }

        /// <summary>Pure: the bottom node a <c>USModuleGreeble</c> config makes its details wait for (the
        /// first it names); null when it checks none.</summary>
        internal static string CheckedBottomNode(ConfigNode config)
        {
            if (!IsTrue(config.GetValue("IsActive") ?? "True") || !IsTrue(config.GetValue("CheckBottomNode") ?? "True")) return null;
            string node = (config.GetValue("BottomNodeName") ?? string.Empty).Split(SemicolonOnly)[0].Trim();
            return node.Length > 0 ? node : null;
        }

        /// <summary>
        /// <c>USModuleGreeble.OnStart</c>: details that show while switched on and, on a part that checks its
        /// bottom node, while something hangs on it. The last of several nodes that the part has decides. A
        /// node the part has no longer (another shape's) does not count.
        /// </summary>
        private static void AddDetails(
            GhostSwitchPlan plan, ConfigNode config, ConfigNode saved, ConfigNode snapshotPart)
        {
            bool shown = IsTrue(saved?.GetValue("IsActive") ?? config.GetValue("IsActive") ?? "True");
            if (shown && IsTrue(config.GetValue("CheckBottomNode") ?? "True"))
                foreach (string node in (config.GetValue("BottomNodeName") ?? string.Empty).Split(SemicolonOnly))
                {
                    bool? attached = IsAttached(snapshotPart, node.Trim());
                    if (attached.HasValue) shown = attached.Value;
                }
            AddShown(plan, UsGreeble, config.GetValue("GreebleTransform"), shown, true);
        }

        /// <summary>Pure: whether a part hangs on the named stack node of a saved part (its
        /// <c>attN = id, partIndex</c> lines, -1 for none); null when it has no such node.</summary>
        internal static bool? IsAttached(ConfigNode snapshotPart, string node)
        {
            if (snapshotPart == null || string.IsNullOrEmpty(node)) return null;
            foreach (string line in snapshotPart.GetValues("attN"))
            {
                string[] fields = line.Split(',');
                if (fields.Length < 2 || fields[0].Trim() != node
                    || !int.TryParse(fields[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int index)) continue;
                return index >= 0;
            }
            return null;
        }

        /// <summary>
        /// <c>ModuleHabTechSolarPanel.FinishUpgradeApplying</c>: each upgrade's objects show only while a part
        /// that gives this upgrade is stored in the module's own inventory.
        /// </summary>
        private static void AddUpgradeMounts(
            GhostSwitchPlan plan, ConfigNode config, ConfigNode saved, Func<string, ConfigNode> partConfigOf)
        {
            var stored = new HashSet<string>(StringComparer.Ordinal);
            ConfigNode[] parts = saved?.GetNode("STOREDPARTS")?.GetNodes("STOREDPART") ?? new ConfigNode[0];
            foreach (ConfigNode part in parts)
            {
                string upgrade = FindModule(partConfigOf?.Invoke(part.GetValue("partName")), HabTechItem, 0)
                    ?.GetValue("upgradeName");
                if (upgrade != null) stored.Add(upgrade);
            }
            foreach (ConfigNode upgrade in config.GetNodes("UPGRADES"))
                foreach (string target in upgrade.GetValues("transform"))
                    AddShown(plan, HabTechUpgrades, target, stored.Contains(upgrade.GetValue("upgradeName") ?? string.Empty), false);
        }

        /// <summary>
        /// <c>ModuleTundraSoot.OnStart</c>: the soot textures of the chosen flight count, their strength
        /// (with the soot switched off, that of the step before) and up to three decals, each with its place on
        /// the skin. Its shader is already on the prefab, which <c>OnLoad</c> changed.
        /// </summary>
        private static void AddSootAndDecals(GhostSwitchPlan plan, ConfigNode config, ConfigNode saved)
        {
            ConfigNode[] soots = config.GetNodes("SOOT");
            int selected = ReadIndex("selectedIndex", config, saved);
            ConfigNode soot = selected >= 0 && selected < soots.Length ? soots[selected] : null;
            ConfigNode strength = soot;
            if (soot != null && !IsTrue(saved?.GetValue("toggleSoot") ?? config.GetValue("toggleSoot")))
            {
                string before = soot.GetValue("transitionsFrom");
                strength = string.IsNullOrEmpty(before) ? null : Array.Find(soots, s => s.GetValue("name") == before);
            }
            float[] state = Numbers(strength?.GetValue("sootState"), 2);
            foreach (string target in Names(config.GetValue("ObjectNames"), SemicolonOnly, null))
            {
                if (soot != null)
                {
                    AddTexture(plan, TundraSoot, target, true, "_Soot1", soot.GetValue("soot1texturePath")?.Trim(), false);
                    AddTexture(plan, TundraSoot, target, true, "_Soot2", soot.GetValue("soot2texturePath")?.Trim(), false);
                }
                if (state != null)
                {
                    AddNumbers(plan, target, "_Soot1Alpha", state[0]);
                    AddNumbers(plan, target, "_Soot2Alpha", state[1]);
                }
                foreach (ConfigNode flag in config.GetNodes("FLAG"))
                {
                    string name = flag.GetValue("name")?.Trim();
                    string property = flag.GetValue("flagPrefix")?.Trim() + name;
                    string active = "Flag" + name + "Active", path = "Flag" + name + "TexturePath";
                    float[] tiling = Numbers(flag.GetValue("Tiling"), 2), offset = Numbers(flag.GetValue("Offset"), 2);
                    if (!IsTrue(saved?.GetValue(active) ?? config.GetValue(active)))
                    {
                        AddNumbers(plan, target, property + "Alpha", 0f);
                        continue;
                    }
                    if (tiling == null || offset == null) continue;
                    AddTexture(plan, TundraSoot, target, true, property,
                        (saved?.GetValue(path) ?? config.GetValue(path))?.Trim(), false);
                    AddNumbers(plan, target, property + "_ST", tiling[0], tiling[1], offset[0], offset[1]);
                    AddNumbers(plan, target, property + "Alpha", Numbers(flag.GetValue("Alpha"), 1)?[0] ?? 1f);
                    AddNumbers(plan, target, property + "Spec", Numbers(flag.GetValue("Spec"), 1)?[0] ?? 1f);
                }
            }
        }

        private static void AddNumbers(GhostSwitchPlan plan, string target, string property, params float[] values)
            => plan.Numbers.Add(new MaterialNumberRule { ObjectName = target, ShaderProperty = property, Values = values });

        /// <summary>Pure: the first <paramref name="count"/> numbers of a comma list; null when it has fewer.</summary>
        private static float[] Numbers(string text, int count)
        {
            string[] items = text?.Split(',');
            if (items == null || items.Length < count) return null;
            var values = new float[count];
            for (int i = 0; i < count; i++)
                if (!float.TryParse(items[i], NumberStyles.Float, CultureInfo.InvariantCulture, out values[i])) return null;
            return values;
        }

        private static void AddListedTextures(
            GhostSwitchPlan plan, string name, ConfigNode config, ConfigNode saved, char[] split)
        {
            int selected = ReadIndex("selectedTexture", config, saved);
            string root = config.GetValue("textureRootFolder")?.Trim();
            List<string> objects = Names(config.GetValue("objectNames"), split, null);
            List<string> maps = Names(config.GetValue("mapNames"), split, root);
            // Each of Interstellar's choices may name one texture per object.
            string all = config.GetValue("textureNames") ?? string.Empty;
            var textures = new List<List<string>>();
            if (split == SemicolonOnly)
                foreach (string texture in Names(all, split, root)) textures.Add(new List<string> { texture });
            else
                foreach (string choice in all.Split(SemicolonOnly)) textures.Add(Names(choice, split, root));
            List<string> chosen = selected >= 0 && selected < textures.Count ? textures[selected] : null;
            string map = selected >= 0 && selected < maps.Count ? maps[selected] : null;
            for (int o = 0; o < objects.Count; o++)
            {
                if (chosen != null && chosen.Count > 0)
                    AddTexture(plan, name, objects[o], true, "_MainTex", chosen[o < chosen.Count ? o : 0], false);
                if (map != null) AddMap(plan, name, config, objects[o], true, map);
            }
        }

        private static void AddNodeTextures(GhostSwitchPlan plan, string name, ConfigNode config, ConfigNode saved)
        {
            int selected = ReadIndex("selectedTexture", config, saved);
            List<string> textures = NodeNames(config, "textures");
            if (selected < 0 || selected >= textures.Count) return;
            List<string> maps = NodeNames(config, "additionalMap");
            foreach (string target in NodeNames(config, "objects"))
            {
                AddTexture(plan, name, target, false, "_MainTex", textures[selected], false);
                if (selected < maps.Count) AddMap(plan, name, config, target, false, maps[selected]);
            }
        }

        /// <summary><c>WBITextureSwitcher.SetTexture</c>: the chosen TEXTURE node's two maps, both loaded as
        /// plain textures, on every object of the one name.</summary>
        private static void AddWildBlueTextures(GhostSwitchPlan plan, ConfigNode config, ConfigNode saved)
        {
            ConfigNode[] options = config.GetNodes("TEXTURE");
            int selected = ReadIndex("selectedIndex", config, saved);
            string diffuse = selected >= 0 && selected < options.Length ? options[selected].GetValue("diffuseMap")?.Trim() : null;
            if (string.IsNullOrEmpty(diffuse)) return;
            string normal = options[selected].GetValue("normalMap")?.Trim();
            string target = config.GetValue("transformName");
            if (string.IsNullOrEmpty(target)) return;
            AddTexture(plan, WildBlueTextureSwitch, target, true, "_MainTex", diffuse, false);
            if (!string.IsNullOrEmpty(normal)) AddTexture(plan, WildBlueTextureSwitch, target, true, "_BumpMap", normal, false);
        }

        private static void AddMap(
            GhostSwitchPlan plan, string name, ConfigNode config, string target, bool everyMatch, string map)
        {
            string property = config.GetValue("additionalMapType")?.Trim();
            string normal = config.GetValue("mapIsNormal");
            AddTexture(plan, name, target, everyMatch, string.IsNullOrEmpty(property) ? "_BumpMap" : property, map,
                normal == null || IsTrue(normal));
        }

        private static void AddTexture(GhostSwitchPlan plan, string name, string target, bool everyMatch,
            string property, string path, bool isNormal)
            => plan.Textures.Add(new TextureSwitchRule
            {
                ModuleName = name, ObjectName = target, EveryMatch = everyMatch, ShaderProperty = property,
                TexturePath = path, IsNormalMap = isNormal,
            });

        private static List<string> NodeNames(ConfigNode config, string node)
        {
            var list = new List<string>();
            foreach (ConfigNode n in config.GetNodes(node))
                foreach (string value in n.GetValues("name"))
                    if (value.Trim().Length > 0) list.Add(value.Trim());
            return list;
        }

        /// <summary>Pure: a switch module's list: empty items dropped, the root folder put before each,
        /// and a backslash read as a slash.</summary>
        internal static List<string> Names(string text, char[] split, string root)
        {
            var list = new List<string>();
            if (text == null) return list;
            foreach (string item in text.Split(split))
                if (item.Length > 0) list.Add(((root ?? string.Empty) + item.Trim()).Replace('\\', '/'));
            return list;
        }

        private static int ReadIndex(string field, ConfigNode config, ConfigNode saved)
            => int.TryParse(saved?.GetValue(field) ?? config.GetValue(field), NumberStyles.Integer,
                CultureInfo.InvariantCulture, out int index) ? index : 0;

        private static bool IsTrue(string text)
            => text != null && string.Equals(text.Trim(), "True", StringComparison.OrdinalIgnoreCase);

        private static ConfigNode FindModule(ConfigNode part, string name, int ordinal)
        {
            if (part == null) return null;
            foreach (ConfigNode module in part.GetNodes("MODULE"))
                if (module.GetValue("name") == name && ordinal-- == 0) return module;
            return null;
        }
    }
}
